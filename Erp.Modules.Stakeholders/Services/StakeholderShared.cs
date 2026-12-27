using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Stakeholders.Services
{
    /// <summary>What the module's services share: numbers, transactions and reading one stakeholder's money.</summary>
    internal static class StakeholderShared
    {
        public static void Require(this IStakeholderUserContext user, string permission)
        {
            if (!user.HasPermission(permission)) throw new StakeholderDomainException("You do not have permission to do this.");
        }

        /// <summary>Call inside the saving transaction. Year 0 gives a running code (STK-00001).</summary>
        public static async Task<string> NextNumberAsync(IStakeholdersUnitOfWork uow, string prefix, int year, string? by)
        {
            var seq = await uow.StakeholderSequences.Query().FirstOrDefaultAsync(s => s.Key == prefix && s.Year == year);
            if (seq is null)
            {
                seq = new StakeholderSequence { Key = prefix, Year = year, CreatedBy = by };
                await uow.StakeholderSequences.AddAsync(seq);
            }
            seq.LastNumber++;
            return year == 0 ? $"{prefix}-{seq.LastNumber:00000}" : $"{prefix}-{year}-{seq.LastNumber:0000}";
        }

        public static async Task<T> InTransactionAsync<T>(IStakeholdersUnitOfWork uow, Func<Task<T>> operation)
        {
            try { return await uow.ExecuteInTransactionAsync(operation); }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_Entry_Opening", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new StakeholderDomainException("This stakeholder already has an opening balance.");
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException
                || ex.InnerException?.Message.Contains("IX_Sequence", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new StakeholderDomainException("Someone else saved at the same moment. Please try again.");
            }
        }

        public static async Task<StakeholderDetailsDto> BuildDetailsAsync(IStakeholdersUnitOfWork uow, Stakeholder s, DateTime today)
        {
            var account = await uow.StakeholderAccounts.Query().AsNoTracking().Include(a => a.Plans)
                .FirstAsync(a => a.StakeholderId == s.Id && a.Kind == StakeholderAccountKind.Deposit);
            var entries = await uow.StakeholderEntries.Query().AsNoTracking()
                .Where(e => e.AccountId == account.Id && (e.Status == EntryStatus.Draft || e.Status == EntryStatus.Posted)).ToListAsync();
            var posted = entries.Where(e => e.Status == EntryStatus.Posted).ToList();
            var dues = DueCalculator.Build(account.Plans, posted, today, showAhead: 1);
            var month = StakeholderAccount.MonthOf(today);
            var dto = new StakeholderDetailsDto
            {
                Profile = ToEdit(s), UserId = s.UserId, Dues = dues,
                Deposited = posted.Where(e => e.Type != EntryType.Withdrawal).Sum(e => e.Amount),
                Withdrawn = posted.Where(e => e.Type == EntryType.Withdrawal).Sum(e => e.Amount),
                Plans = account.Plans.OrderBy(p => p.StartMonth).Select(p => new PlanDto
                {
                    MonthlyAmount = p.MonthlyAmount, DueDay = p.DueDay, StartMonth = p.StartMonth, EndMonth = p.EndMonth, IsCurrent = p.Covers(month)
                }).ToList(),
                Drafts = entries.Where(e => e.Status == EntryStatus.Draft).OrderBy(e => e.EntryDate).ThenBy(e => e.Id)
                    .Select(e => ToListItem(e, $"{s.Code} - {s.Name}")).ToList()
            };
            var balance = 0m;
            foreach (var e in Ordered(posted))
            {
                balance += e.Signed;
                dto.Statement.Add(new StatementLineDto
                {
                    EntryId = e.Id, Number = e.Number, Date = e.EntryDate, Type = e.Type, Details = Describe(e, dues.Covers.GetValueOrDefault(e.Id)),
                    In = e.Signed > 0 ? e.Amount : 0, Out = e.Signed < 0 ? e.Amount : 0, Balance = balance
                });
            }
            return dto;
        }

        /// <summary>Statement order: the opening balance, then by date, money in before money out on the same day.</summary>
        public static IEnumerable<StakeholderEntry> Ordered(IEnumerable<StakeholderEntry> entries) =>
            entries.OrderBy(e => e.Type != EntryType.Opening).ThenBy(e => e.EntryDate).ThenBy(e => e.Type).ThenBy(e => e.Id);

        private static string Describe(StakeholderEntry e, List<MonthCover>? covers)
        {
            var what = e.Type switch
            {
                EntryType.Opening => "Opening balance",
                EntryType.Withdrawal => $"Withdrawal, {MethodName(e.Method)}",
                _ => $"Deposit, {MethodName(e.Method)}"
            };
            if (covers is { Count: > 0 }) what += " for " + MonthNames(covers.Select(c => c.Month));
            return e.Reference is null || e.Type == EntryType.Opening ? what : $"{what} ({e.Reference})";
        }

        /// <summary>"Feb 2026 to Apr 2026" for a run of months, else each one.</summary>
        public static string MonthNames(IEnumerable<DateTime> months)
        {
            var list = months.OrderBy(m => m).ToList();
            var runs = new List<(DateTime From, DateTime To)>();
            foreach (var m in list)
                if (runs.Count > 0 && runs[^1].To.AddMonths(1) == m) runs[^1] = (runs[^1].From, m);
                else runs.Add((m, m));
            return string.Join(", ", runs.Select(r => r.From == r.To ? r.From.ToString("MMM yyyy") : $"{r.From:MMM yyyy} to {r.To:MMM yyyy}"));
        }

        public static string MethodName(PaymentMethod m) => m switch
        {
            PaymentMethod.BankTransfer => "bank transfer", PaymentMethod.MobileBanking => "mobile banking", _ => m.ToString().ToLowerInvariant()
        };

        public static StakeholderEditDto ToEdit(Stakeholder s) => new()
        {
            Id = s.Id, Code = s.Code, Name = s.Name, Phone = s.Phone, Email = s.Email, Address = s.Address, NationalId = s.NationalId,
            BankDetails = s.BankDetails, NomineeName = s.NomineeName, NomineeRelation = s.NomineeRelation, NomineePhone = s.NomineePhone,
            Notes = s.Notes, IsActive = s.IsActive
        };

        public static EntryListItemDto ToListItem(StakeholderEntry e, string label) => new()
        {
            Id = e.Id, Number = e.Number, Type = e.Type, Date = e.EntryDate, StakeholderId = e.StakeholderId, StakeholderLabel = label,
            Reference = e.Reference, Amount = e.Amount, Status = e.Status, SubmittedByStakeholder = e.SubmittedByStakeholder, CancelReason = e.CancelReason
        };

        public static void CheckPlan(StakeholderAccount account, EntryType type, EntryInput input, DateTime today)
        {
            if (type != EntryType.Deposit || input.Use == DepositUse.Extra) return;
            if (account.Plans.Count == 0) throw new StakeholderDomainException("There is no monthly plan, so this can only be an open deposit.");
            var limit = StakeholderAccount.MonthOf(today).AddMonths(DueCalculator.MaxMonthsAhead);
            if (input.Use != DepositUse.ChosenMonths) return;
            foreach (var m in (input.Months ?? Array.Empty<DateTime>()).Select(StakeholderAccount.MonthOf))
                if (m > limit || !account.Plans.Any(p => p.Covers(m))) throw new StakeholderDomainException($"{m:MMMM yyyy} is not in the monthly plan.");
        }

        public static async Task<EntryFormOptions> FormOptionsAsync(IStakeholdersUnitOfWork uow, Stakeholder s)
        {
            var account = await uow.StakeholderAccounts.Query().AsNoTracking().Include(a => a.Plans)
                .FirstAsync(a => a.StakeholderId == s.Id && a.Kind == StakeholderAccountKind.Deposit);
            var posted = await uow.StakeholderEntries.Query().AsNoTracking().Where(e => e.AccountId == account.Id && e.Status == EntryStatus.Posted).ToListAsync();
            var dues = DueCalculator.Build(account.Plans, posted, DateTime.Today, showAhead: 12);
            return new EntryFormOptions
            {
                StakeholderLabel = $"{s.Code} - {s.Name}", Balance = posted.Sum(e => e.Signed), HasPlan = dues.Months.Count > 0,
                TotalDue = dues.TotalDue, OpenMonths = dues.Months.Where(m => m.Remaining > 0).ToList()
            };
        }

        public static Task<SlipFile?> SlipAsync(IStakeholdersUnitOfWork uow, int entryId) =>
            uow.EntrySlips.Query().AsNoTracking().Where(x => x.EntryId == entryId).Select(x => new SlipFile(x.FileName, x.ContentType, x.Content)).FirstOrDefaultAsync();

        public static async Task<EntryDetailsDto> BuildEntryAsync(IStakeholdersUnitOfWork uow, StakeholderEntry e, Stakeholder s, DateTime today)
        {
            var dto = new EntryDetailsDto
            {
                Id = e.Id, Number = e.Number, Type = e.Type, StakeholderId = e.StakeholderId, EntryDate = e.EntryDate, Amount = e.Amount,
                AccountCode = e.AccountCode, Method = e.Method, Reference = e.Reference, Notes = e.Notes, Use = e.Use, Months = e.Months.ToList(),
                Status = e.Status, StakeholderCode = s.Code, StakeholderName = s.Name, StakeholderPhone = s.Phone, CreatedBy = e.CreatedBy,
                PostedBy = e.PostedBy, PostedAt = e.PostedAt, CancelReason = e.CancelReason, ReversalReason = e.ReversalReason,
                SubmittedByStakeholder = e.SubmittedByStakeholder, HasSlip = await uow.EntrySlips.ExistsAsync(x => x.EntryId == e.Id),
                ReceiptHeading = (await uow.StakeholderSettings.Query().AsNoTracking().FirstOrDefaultAsync())?.ReceiptHeading
            };
            if (e.Status == EntryStatus.Posted && e.IsForDues)
            {
                var account = await uow.StakeholderAccounts.Query().AsNoTracking().Include(a => a.Plans).FirstAsync(a => a.Id == e.AccountId);
                var posted = await uow.StakeholderEntries.Query().AsNoTracking()
                    .Where(x => x.AccountId == e.AccountId && x.Status == EntryStatus.Posted).ToListAsync();
                dto.Covers = DueCalculator.Build(account.Plans, posted, today).Covers.GetValueOrDefault(e.Id) ?? new();
            }
            return dto;
        }
    }
}
