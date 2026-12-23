using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;

namespace Erp.Modules.Accounting.Services
{
    public interface IFiscalYearService
    {
        Task<List<FiscalYearDto>> ListAsync();
        Task<FiscalYearDto?> GetAsync(int id);
        Task<int> CreateAsync(string name, DateTime startMonth);
        Task SoftCloseAsync(int periodId);
        Task HardLockAsync(int periodId);
        Task ReopenAsync(int periodId, string? reason);
        /// <summary>What closing the year would post, and what is stopping it.</summary>
        Task<ClosingPreviewDto?> PreviewClosingAsync(int yearId, int? retainedEarningsAccountId);
        /// <summary>
        /// Posts the closing entry (income and expense to retained earnings), hard-locks every period and marks the year closed,
        /// all in one transaction. Balance-sheet balances other than retained earnings are verified unchanged.
        /// </summary>
        Task<int> CloseYearAsync(int yearId, int retainedEarningsAccountId);
    }

    public class FiscalYearService : IFiscalYearService
    {
        private const string Entity = "FiscalPeriod";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;
        private readonly IVoucherService _vouchers;
        private readonly IAccountingEventPublisher _events;

        public FiscalYearService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit,
            IVoucherService vouchers, IAccountingEventPublisher events)
        {
            _vouchers = vouchers;
            _events = events;
            _uow = uow;
            _user = user;
            _audit = audit;
        }

        public async Task<List<FiscalYearDto>> ListAsync() =>
            (await _uow.FiscalYears.ListAsync(_user.CompanyId)).Select(y => new FiscalYearDto
            {
                Id = y.Id, Name = y.Name, StartDate = y.StartDate, EndDate = y.EndDate, IsClosed = y.IsClosed
            }).ToList();

        public async Task<FiscalYearDto?> GetAsync(int id) =>
            (await _uow.FiscalYears.GetWithPeriodsAsync(id, _user.CompanyId))?.ToDto();

        public async Task<int> CreateAsync(string name, DateTime startMonth)
        {
            var year = FiscalYear.Create(_user.CompanyId, name, startMonth);
            if (await _uow.FiscalYears.OverlapsAsync(_user.CompanyId, year.StartDate, year.EndDate))
                throw new AccountingDomainException("The fiscal year overlaps an existing fiscal year.");
            // Voucher numbers are written with the year's name, so it must be unique.
            if ((await _uow.FiscalYears.ListAsync(_user.CompanyId)).Any(y => string.Equals(y.Name, year.Name, StringComparison.OrdinalIgnoreCase)))
                throw new AccountingDomainException($"There is already a fiscal year named '{year.Name}'. Choose another name.");
            year.CreatedBy = _user.UserName;
            foreach (var p in year.Periods) p.CreatedBy = _user.UserName;

            await _uow.FiscalYears.AddAsync(year);
            await _uow.SaveChangesAsync(); // need the generated Id for the audit row
            await _audit.LogAsync("Create", "FiscalYear", year.Id, after: new { year.Name, year.StartDate, year.EndDate });
            await _uow.SaveChangesAsync();
            return year.Id;
        }

        public Task SoftCloseAsync(int periodId) =>
            ChangeAsync(periodId, "SoftClose", (p, user, _) => p.SoftClose(user), null);

        public Task HardLockAsync(int periodId) =>
            ChangeAsync(periodId, "HardLock", (p, user, _) => p.HardLock(user), null);

        public Task ReopenAsync(int periodId, string? reason)
        {
            if (!_user.HasPermission(AccountingPermissions.PeriodReopen))
                throw new AccountingDomainException("You do not have permission to reopen periods.");
            return ChangeAsync(periodId, "Reopen",
                (p, user, r) => p.Reopen(user, r, p.FiscalYear?.IsClosed ?? false), reason);
        }

        private async Task ChangeAsync(int periodId, string action, Action<FiscalPeriod, string?, string?> apply, string? reason)
        {
            var period = await _uow.FiscalPeriods.GetAsync(periodId, _user.CompanyId)
                         ?? throw new AccountingDomainException("Period not found.");
            var before = new { period.Status };
            apply(period, _user.UserName, reason);
            await _audit.LogAsync(action, Entity, period.Id, before, new { period.Status }, reason);
            await _uow.SaveChangesAsync();
            if (period.Status is PeriodStatus.SoftClosed or PeriodStatus.HardLocked)
                await _events.PublishAsync(new PeriodLocked(period.Id, period.Name, period.FiscalYearId, period.Status.ToString(), _user.UserName, DateTime.UtcNow));
        }

        // ---------------- year-end closing ----------------

        public async Task<ClosingPreviewDto?> PreviewClosingAsync(int yearId, int? retainedEarningsAccountId)
        {
            var year = await _uow.FiscalYears.GetWithPeriodsAsync(yearId, _user.CompanyId);
            if (year is null) return null;
            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            var preview = new ClosingPreviewDto
            {
                FiscalYearId = year.Id, FiscalYearName = year.Name, ClosingDate = year.EndDate,
                EquityAccounts = accounts.Where(a => a.AccountType == AccountType.Equity && a.CanReceivePostings && !a.IsControlAccount)
                    .OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => a.ToNodeDto()).ToList()
            };

            if (year.IsClosed) preview.Errors.Add("This fiscal year is already closed.");
            var earlier = (await _uow.FiscalYears.ListAsync(_user.CompanyId)).Where(y => y.EndDate < year.StartDate && !y.IsClosed).ToList();
            if (earlier.Count > 0) preview.Errors.Add($"Close the earlier year first: {string.Join(", ", earlier.Select(y => y.Name))}.");

            var unposted = await _uow.Vouchers.FindAsync(v => !v.IsDeleted && v.CompanyId == _user.CompanyId && v.VoucherDate >= year.StartDate
                && v.VoucherDate <= year.EndDate && (v.Status == VoucherStatus.Draft || v.Status == VoucherStatus.PendingApproval || v.Status == VoucherStatus.Approved));
            if (unposted.Count > 0) preview.Errors.Add($"{unposted.Count} voucher(s) dated in this year are still draft, pending or approved. Post, reject or delete them first.");

            var last = year.Periods.OrderBy(p => p.EndDate).Last();
            if (last.Status == PeriodStatus.HardLocked && !year.IsClosed)
                preview.Errors.Add($"The last period ({last.Name}) is hard-locked, so the closing entry cannot be posted. Reopen it first.");

            Account? retained = null;
            if (retainedEarningsAccountId is int reId)
            {
                retained = accounts.FirstOrDefault(a => a.Id == reId);
                if (retained is null || retained.AccountType != AccountType.Equity || !retained.CanReceivePostings)
                    preview.Errors.Add("Retained earnings must be an active, postable equity account.");
                else { preview.RetainedEarningsAccountId = retained.Id; preview.RetainedEarningsName = $"{retained.Code} {retained.Name}"; }
            }
            else preview.Errors.Add("Choose the retained earnings account.");

            var balances = await PnlBalancesAsync(accounts, year.EndDate);
            if (balances.Count == 0) preview.Errors.Add("There are no income or expense balances to close.");
            else if (retained != null && preview.Errors.Count(e => e.StartsWith("Retained")) == 0)
            {
                var result = YearEndClosing.Build(balances, retained.Id);
                var byId = accounts.ToDictionary(a => a.Id);
                preview.Lines = result.Lines.Select(l => new ClosingLineDto
                    { AccountCode = byId[l.AccountId].Code, AccountName = byId[l.AccountId].Name, Debit = l.Debit, Credit = l.Credit }).ToList();
                preview.TotalIncome = result.TotalIncome;
                preview.TotalExpense = result.TotalExpense;
            }
            return preview;
        }

        public async Task<int> CloseYearAsync(int yearId, int retainedEarningsAccountId)
        {
            _user.Require(AccountingPermissions.YearClose);
            var preview = await PreviewClosingAsync(yearId, retainedEarningsAccountId) ?? throw new AccountingDomainException("The fiscal year was not found.");
            if (!preview.CanClose) throw new AccountingDomainException(string.Join(" ", preview.Errors.DefaultIfEmpty("Nothing to close.")));

            var accounts = await _uow.Accounts.ListAsync(_user.CompanyId);
            var balances = await PnlBalancesAsync(accounts, preview.ClosingDate);
            var result = YearEndClosing.Build(balances, retainedEarningsAccountId);
            var guarded = BalanceSheetNets(accounts, await Totals(preview.ClosingDate), retainedEarningsAccountId);

            int voucherId;
            try
            {
                voucherId = await _uow.ExecuteInTransactionAsync(async () =>
                {
                    var year = await _uow.FiscalYears.GetWithPeriodsAsync(yearId, _user.CompanyId)
                               ?? throw new AccountingDomainException("The fiscal year was not found.");
                    var id = await _vouchers.PostYearEndClosingAsync(year.EndDate, $"Year-end closing {year.Name}", result.Lines);

                    // prove the closing touched nothing but income, expense and retained earnings
                    await _uow.SaveChangesAsync(); // make the new ledger entries visible to the query below
                    var after = BalanceSheetNets(accounts, await Totals(year.EndDate), retainedEarningsAccountId);
                    var changed = guarded.Where(kv => !after.TryGetValue(kv.Key, out var v) || v != kv.Value).Select(kv => kv.Key).ToList();
                    if (changed.Count > 0) throw new AccountingDomainException("Closing would change balance-sheet balances other than retained earnings; it was cancelled.");

                    foreach (var p in year.Periods.Where(p => p.Status != PeriodStatus.HardLocked))
                    {
                        var before = new { p.Status };
                        p.HardLock(_user.UserName);
                        await _audit.LogAsync("HardLock", Entity, p.Id, before, new { p.Status }, "Fiscal year closed");
                    }
                    year.Close(_user.UserName, id);
                    await _audit.LogAsync("Close", "FiscalYear", year.Id, after: new { year.Name, ClosingVoucherId = id, NetProfit = result.NetProfit });
                    return id;
                });
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException ex) when (ex is Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
            {
                throw new AccountingDomainException("Another posting was in progress. Nothing was closed; please try again.");
            }

            await _events.PublishAsync(new FiscalYearClosed(yearId, preview.FiscalYearName, voucherId, result.NetProfit, _user.UserName, DateTime.UtcNow));
            return voucherId;
        }

        private async Task<List<AccountTotals>> Totals(DateTime to) =>
            ReportBuilder.ApplyOpeningBalances(await _uow.Accounts.ListAsync(_user.CompanyId),
                await _uow.LedgerEntries.GetTotalsAsync(_user.CompanyId, DateTime.MinValue, to), DateTime.MinValue, to);

        private async Task<List<YearEndClosing.Balance>> PnlBalancesAsync(IEnumerable<Account> accounts, DateTime to)
        {
            var totals = (await Totals(to)).ToDictionary(t => t.AccountId);
            return accounts.Where(a => !a.IsGroup && a.AccountType is AccountType.Income or AccountType.Expense)
                .Select(a => totals.TryGetValue(a.Id, out var t)
                    ? new YearEndClosing.Balance(a.Id, a.Code, a.Name, a.AccountType, t.OpenDebit + t.PeriodDebit - t.OpenCredit - t.PeriodCredit)
                    : new YearEndClosing.Balance(a.Id, a.Code, a.Name, a.AccountType, 0m))
                .Where(b => b.Net != 0).ToList();
        }

        private static Dictionary<int, decimal> BalanceSheetNets(IEnumerable<Account> accounts, IEnumerable<AccountTotals> totals, int retainedEarningsId)
        {
            var byId = totals.ToDictionary(t => t.AccountId);
            return accounts.Where(a => !a.IsGroup && a.AccountType is AccountType.Asset or AccountType.Liability or AccountType.Equity && a.Id != retainedEarningsId)
                .ToDictionary(a => a.Id, a => byId.TryGetValue(a.Id, out var t) ? t.OpenDebit + t.PeriodDebit - t.OpenCredit - t.PeriodCredit : 0m);
        }
    }
}
