using Erp.Core.Contracts.Accounting;
using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Repositories;
using Erp.Modules.Stakeholders.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Stakeholders.Services
{
    /// <summary>Profiles, monthly plans and settings.</summary>
    public interface IStakeholderService
    {
        /// <summary><paramref name="show"/>: "due" (something unpaid), "inactive", "all"; otherwise active ones.</summary>
        Task<List<StakeholderListItemDto>> ListAsync(string? term = null, string? show = null);
        Task<StakeholderDetailsDto?> GetAsync(int id);
        Task<StakeholderEditDto?> GetForEditAsync(int id);
        Task<int> SaveAsync(StakeholderEditDto dto);
        /// <summary>Starts a monthly plan from a month, replacing what was planned from that month on.</summary>
        Task SetPlanAsync(int id, PlanInput input);
        Task StopPlanAsync(int id, DateTime? fromMonth);
        Task<StakeholderSettingsDto> GetSettingsAsync();
        Task SaveSettingsAsync(StakeholderSettingsDto dto);
    }

    public class StakeholderService : IStakeholderService
    {
        private readonly IStakeholdersUnitOfWork _uow;
        private readonly IStakeholderUserContext _user;
        private readonly IPurchaseAccountingGateway? _accounting;

        public StakeholderService(IStakeholdersUnitOfWork uow, IStakeholderUserContext user, IPurchaseAccountingGateway? accounting = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
        }

        public async Task<List<StakeholderListItemDto>> ListAsync(string? term = null, string? show = null)
        {
            _user.Require(StakeholderPermissions.StakeholderView);
            var q = _uow.Stakeholders.Query().AsNoTracking().Where(s => !s.IsDeleted);
            if (show == "inactive") q = q.Where(s => !s.IsActive);
            else if (show is not ("all" or "due")) q = q.Where(s => s.IsActive);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(s => s.Name.Contains(t) || s.Code.Contains(t) || (s.Phone != null && s.Phone.Contains(t)));
            }
            var people = await q.OrderBy(s => s.Name).ThenBy(s => s.Code).ToListAsync();
            var accounts = await _uow.StakeholderAccounts.Query().AsNoTracking().Include(a => a.Plans)
                .Where(a => a.Kind == StakeholderAccountKind.Deposit && q.Any(s => s.Id == a.StakeholderId)).ToDictionaryAsync(a => a.StakeholderId);
            var entries = (await _uow.StakeholderEntries.Query().AsNoTracking()
                .Where(e => e.Status == EntryStatus.Posted && q.Any(s => s.Id == e.StakeholderId)).ToListAsync()).ToLookup(e => e.AccountId);
            var today = DateTime.Today;
            var month = StakeholderAccount.MonthOf(today);
            var rows = people.Select(s =>
            {
                var account = accounts[s.Id];
                var mine = entries[account.Id].ToList();
                var dues = DueCalculator.Build(account.Plans, mine, today);
                return new StakeholderListItemDto
                {
                    Id = s.Id, Code = s.Code, Name = s.Name, Phone = s.Phone, IsActive = s.IsActive, HasLogin = s.UserId is not null,
                    Monthly = account.Plans.FirstOrDefault(p => p.Covers(month))?.MonthlyAmount,
                    Deposited = mine.Where(e => e.Type != EntryType.Withdrawal).Sum(e => e.Amount),
                    Withdrawn = mine.Where(e => e.Type == EntryType.Withdrawal).Sum(e => e.Amount),
                    TotalDue = dues.TotalDue, Overdue = dues.Overdue
                };
            }).ToList();
            return show == "due" ? rows.Where(r => r.TotalDue > 0).ToList() : rows;
        }

        private Task<Stakeholder?> FindAsync(int id) => _uow.Stakeholders.Query().AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted);

        public async Task<StakeholderDetailsDto?> GetAsync(int id)
        {
            _user.Require(StakeholderPermissions.StakeholderView);
            return await FindAsync(id) is { } s ? await StakeholderShared.BuildDetailsAsync(_uow, s, DateTime.Today) : null;
        }

        public async Task<StakeholderEditDto?> GetForEditAsync(int id)
        {
            _user.Require(StakeholderPermissions.StakeholderManage);
            return await FindAsync(id) is { } s ? StakeholderShared.ToEdit(s) : null;
        }

        public async Task<int> SaveAsync(StakeholderEditDto d)
        {
            _user.Require(StakeholderPermissions.StakeholderManage);
            var by = _user.UserName;
            var profile = new StakeholderProfile(d.Name, d.Phone, d.Email, d.Address, d.NationalId, d.BankDetails, d.NomineeName, d.NomineeRelation, d.NomineePhone, d.Notes);
            return await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                Stakeholder s;
                if (d.Id == 0)
                {
                    s = Stakeholder.Create(await StakeholderShared.NextNumberAsync(_uow, "STK", 0, by), profile, by);
                    await _uow.Stakeholders.AddAsync(s);
                }
                else
                {
                    s = await _uow.Stakeholders.Query().FirstOrDefaultAsync(x => x.Id == d.Id && !x.IsDeleted)
                        ?? throw new StakeholderDomainException("The stakeholder was not found.");
                    s.Update(profile, d.IsActive, by);
                }
                await _uow.SaveChangesAsync();
                return s.Id;
            });
        }

        public Task SetPlanAsync(int id, PlanInput i) => ChangePlanAsync(id, (account, paid, today) =>
            account.SetPlan(i.MonthlyAmount, i.DueDay, i.StartMonth ?? throw new StakeholderDomainException("Choose the first month."), i.EndMonth, paid, today, _user.UserName));

        public Task StopPlanAsync(int id, DateTime? fromMonth) => ChangePlanAsync(id, (account, paid, today) =>
            account.StopPlan(fromMonth ?? throw new StakeholderDomainException("Choose the month to stop from."), paid, today, _user.UserName));

        private async Task ChangePlanAsync(int stakeholderId, Action<StakeholderAccount, bool, DateTime> change)
        {
            _user.Require(StakeholderPermissions.StakeholderManage);
            await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                var account = await _uow.StakeholderAccounts.Query().Include(a => a.Plans)
                    .FirstOrDefaultAsync(a => a.StakeholderId == stakeholderId && a.Kind == StakeholderAccountKind.Deposit)
                    ?? throw new StakeholderDomainException("The stakeholder was not found.");
                var paid = await _uow.StakeholderEntries.Query().AnyAsync(e => e.AccountId == account.Id && e.Status == EntryStatus.Posted
                    && e.Type == EntryType.Deposit && e.Use != DepositUse.Extra);
                change(account, paid, DateTime.Today);
                await _uow.SaveChangesAsync();
                return account.Id;
            });
        }

        // ================================================================== settings

        public async Task<StakeholderSettingsDto> GetSettingsAsync()
        {
            _user.Require(StakeholderPermissions.SetupManage);
            var s = await _uow.StakeholderSettings.Query().AsNoTracking().FirstOrDefaultAsync();
            return new StakeholderSettingsDto
            {
                DepositAccount = s?.DepositAccount, OpeningAccount = s?.OpeningAccount, ReceiptHeading = s?.ReceiptHeading,
                Accounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListPostingAccountsAsync(),
                CashAccounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListCashAccountsAsync()
            };
        }

        public async Task SaveSettingsAsync(StakeholderSettingsDto dto)
        {
            var known = await GetSettingsAsync();
            string? Code(string? code, IEnumerable<PostingAccountDto> from, string what)
            {
                var c = Text.Optional(code, what, 50);
                if (c is null || _accounting is null) return c;
                return from.FirstOrDefault(a => string.Equals(a.Code, c, StringComparison.OrdinalIgnoreCase))?.Code
                       ?? throw new StakeholderDomainException($"{what}: account {c} cannot take these postings.");
            }
            var deposit = Code(dto.DepositAccount, known.Accounts, "Stakeholder deposits");
            var opening = Code(dto.OpeningAccount, known.Accounts.Concat(known.CashAccounts), "Other side of opening balances");
            if (deposit is not null && deposit == opening) throw new StakeholderDomainException("The two accounts must be different.");
            var s = await _uow.StakeholderSettings.Query().FirstOrDefaultAsync();
            if (s is null)
            {
                s = new StakeholderSetting { CreatedBy = _user.UserName };
                await _uow.StakeholderSettings.AddAsync(s);
            }
            s.DepositAccount = deposit;
            s.OpeningAccount = opening;
            s.ReceiptHeading = Text.Optional(dto.ReceiptHeading, "The receipt heading", 150);
            s.UpdatedBy = _user.UserName;
            s.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync();
        }
    }
}
