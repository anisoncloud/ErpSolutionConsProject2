using Erp.Core.Contracts.Accounting;
using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Repositories;
using Erp.Modules.Stakeholders.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Stakeholders.Services
{
    /// <summary>
    /// Opening balances, deposits and withdrawals. Posting one counts it in the balance and sends a draft journal to Accounting
    /// (source "Stakeholders", key "STK:{id}"): a deposit is Dr cash or bank, Cr the stakeholder deposits account; a withdrawal is the
    /// reverse; an opening balance is Dr the account chosen on it, Cr stakeholder deposits.
    /// </summary>
    public interface IStakeholderEntryService
    {
        Task<List<EntryListItemDto>> ListAsync(EntryType? type = null, EntryStatus? status = null, DateTime? from = null, DateTime? to = null, string? term = null, bool waiting = false);
        /// <summary>Submissions of stakeholders that the office has not decided on.</summary>
        Task<int> CountWaitingAsync();
        Task<SlipFile?> GetSlipAsync(int id);
        Task<EntryDetailsDto?> GetAsync(int id);
        /// <summary>A new entry with sensible defaults.</summary>
        Task<EntryEditDto> NewAsync(int stakeholderId, EntryType type);
        Task<EntryEditDto?> GetForEditAsync(int id);
        Task<EntryFormOptions> FormOptionsAsync(int stakeholderId, EntryType type);
        /// <summary>A slip replaces the one on the entry; without one the entry keeps what it has.</summary>
        Task<int> SaveAsync(EntryEditDto dto, SlipUpload? slip = null);
        Task PostAsync(int id);
        /// <summary>Sends the journal of a posted entry that has none in Accounting (e.g. its draft was deleted there).</summary>
        Task SendToAccountingAsync(int id);
        Task CancelAsync(int id, string? reason);
        /// <summary>Allowed once Accounting holds no live voucher for it (none, or reversed there).</summary>
        Task ReverseAsync(int id, string? reason);
    }

    public class StakeholderEntryService : IStakeholderEntryService
    {
        public const string Module = "Stakeholders";
        public static string Key(int id) => $"STK:{id}";

        private readonly IStakeholdersUnitOfWork _uow;
        private readonly IStakeholderUserContext _user;
        private readonly IPurchaseAccountingGateway? _accounting;

        public StakeholderEntryService(IStakeholdersUnitOfWork uow, IStakeholderUserContext user, IPurchaseAccountingGateway? accounting = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
        }

        private static string PostPermission(EntryType type) =>
            type == EntryType.Withdrawal ? StakeholderPermissions.WithdrawalApprove : StakeholderPermissions.EntryPost;

        private static string TypeName(EntryType type) => type switch
        {
            EntryType.Opening => "opening balance", EntryType.Withdrawal => "withdrawal", _ => "deposit"
        };

        // ================================================================== reading

        public async Task<List<EntryListItemDto>> ListAsync(EntryType? type = null, EntryStatus? status = null, DateTime? from = null, DateTime? to = null, string? term = null, bool waiting = false)
        {
            _user.Require(StakeholderPermissions.EntryView);
            var q = from e in _uow.StakeholderEntries.Query().AsNoTracking()
                    join s in _uow.Stakeholders.Query() on e.StakeholderId equals s.Id
                    where !e.IsDeleted
                    select new { e, s };
            if (waiting) q = q.Where(x => x.e.SubmittedByStakeholder && x.e.Status == EntryStatus.Draft);
            if (type is EntryType ty) q = q.Where(x => x.e.Type == ty);
            if (status is EntryStatus st) q = q.Where(x => x.e.Status == st);
            if (from is DateTime f) q = q.Where(x => x.e.EntryDate >= f.Date);
            if (to is DateTime t) q = q.Where(x => x.e.EntryDate <= t.Date);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var x1 = term.Trim();
                q = q.Where(x => x.e.Number.Contains(x1) || x.s.Name.Contains(x1) || x.s.Code.Contains(x1) || (x.e.Reference != null && x.e.Reference.Contains(x1)));
            }
            var rows = await q.OrderByDescending(x => x.e.EntryDate).ThenByDescending(x => x.e.Id).Take(500).ToListAsync();
            return rows.Select(x => StakeholderShared.ToListItem(x.e, $"{x.s.Code} - {x.s.Name}")).ToList();
        }

        public Task<int> CountWaitingAsync()
        {
            _user.Require(StakeholderPermissions.EntryView);
            return _uow.StakeholderEntries.Query().CountAsync(e => e.SubmittedByStakeholder && e.Status == EntryStatus.Draft && !e.IsDeleted);
        }

        public Task<SlipFile?> GetSlipAsync(int id)
        {
            _user.Require(StakeholderPermissions.EntryView);
            return StakeholderShared.SlipAsync(_uow, id);
        }

        public async Task<EntryDetailsDto?> GetAsync(int id)
        {
            _user.Require(StakeholderPermissions.EntryView);
            var e = await _uow.StakeholderEntries.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (e is null) return null;
            var s = await _uow.Stakeholders.Query().AsNoTracking().FirstAsync(x => x.Id == e.StakeholderId);
            var dto = await StakeholderShared.BuildEntryAsync(_uow, e, s, DateTime.Today);
            dto.AccountingConnected = _accounting is not null;
            if (_accounting is not null)
            {
                dto.AccountName = (await AccountsAsync(e.Type)).FirstOrDefault(a => string.Equals(a.Code, e.AccountCode, StringComparison.OrdinalIgnoreCase))?.Name;
                if (await FindVoucherAsync(id) is { } v)
                {
                    dto.VoucherId = v.VoucherId;
                    dto.VoucherNo = v.VoucherNo;
                    dto.VoucherStatus = v.Status;
                }
            }
            return dto;
        }

        /// <summary>Cash and bank accounts; an opening balance may also go against an ordinary account (the money may be spent already).</summary>
        private async Task<List<PostingAccountDto>> AccountsAsync(EntryType type)
        {
            if (_accounting is null) return new();
            var list = (await _accounting.ListCashAccountsAsync()).ToList();
            if (type == EntryType.Opening)
            {
                var own = (await SettingsAsync())?.DepositAccount;
                list.AddRange((await _accounting.ListPostingAccountsAsync()).Where(a => !string.Equals(a.Code, own, StringComparison.OrdinalIgnoreCase)));
            }
            return list;
        }

        private Task<StakeholderSetting?> SettingsAsync() => _uow.StakeholderSettings.Query().AsNoTracking().FirstOrDefaultAsync();

        public async Task<EntryFormOptions> FormOptionsAsync(int stakeholderId, EntryType type)
        {
            _user.Require(StakeholderPermissions.EntryManage);
            var s = await StakeholderAsync(stakeholderId);
            var options = await StakeholderShared.FormOptionsAsync(_uow, s);
            options.Accounts = await AccountsAsync(type);
            return options;
        }

        public async Task<EntryEditDto> NewAsync(int stakeholderId, EntryType type)
        {
            var o = await FormOptionsAsync(stakeholderId, type);
            var settings = await SettingsAsync();
            var forDues = type == EntryType.Deposit && o.OpenMonths.Count > 0;
            return new EntryEditDto
            {
                Type = type, StakeholderId = stakeholderId, Use = forDues ? DepositUse.OldestDues : DepositUse.Extra, Amount = forDues ? o.TotalDue : 0,
                AccountCode = type == EntryType.Opening ? settings?.OpeningAccount : o.Accounts.Count == 1 ? o.Accounts[0].Code : null
            };
        }

        public async Task<EntryEditDto?> GetForEditAsync(int id)
        {
            _user.Require(StakeholderPermissions.EntryManage);
            var e = await _uow.StakeholderEntries.Query().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Status == EntryStatus.Draft);
            return e is null ? null : new EntryEditDto
            {
                Id = e.Id, Number = e.Number, Type = e.Type, StakeholderId = e.StakeholderId, EntryDate = e.EntryDate, Amount = e.Amount,
                AccountCode = e.AccountCode, Method = e.Method, Reference = e.Reference, Notes = e.Notes, Use = e.Use, Months = e.Months.ToList(),
                SubmittedByStakeholder = e.SubmittedByStakeholder, HasSlip = await _uow.EntrySlips.ExistsAsync(x => x.EntryId == id)
            };
        }

        // ================================================================== saving

        private async Task<Stakeholder> StakeholderAsync(int id) =>
            await _uow.Stakeholders.Query().AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted)
            ?? throw new StakeholderDomainException("The stakeholder was not found.");

        private Task<StakeholderAccount> AccountAsync(int stakeholderId) =>
            _uow.StakeholderAccounts.Query().Include(a => a.Plans).FirstAsync(a => a.StakeholderId == stakeholderId && a.Kind == StakeholderAccountKind.Deposit);

        private Task<List<StakeholderEntry>> PostedAsync(int accountId) =>
            _uow.StakeholderEntries.Query().AsNoTracking().Where(e => e.AccountId == accountId && e.Status == EntryStatus.Posted).ToListAsync();

        private async Task<StakeholderEntry> LoadAsync(int id) =>
            await _uow.StakeholderEntries.Query().FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted)
            ?? throw new StakeholderDomainException("The entry was not found.");

        public async Task<int> SaveAsync(EntryEditDto dto, SlipUpload? slip = null)
        {
            _user.Require(StakeholderPermissions.EntryManage);
            if (slip is not null) EntrySlip.Check(slip.Content);
            var today = DateTime.Today;
            var by = _user.UserName;
            return await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                // The kind and the person are fixed once the entry has its number.
                var entry = dto.Id == 0 ? null : await LoadAsync(dto.Id);
                var type = entry?.Type ?? dto.Type;
                if (!Enum.IsDefined(type)) throw new StakeholderDomainException("Choose the kind of entry.");
                var s = await StakeholderAsync(entry?.StakeholderId ?? dto.StakeholderId);
                if (entry is null && !s.IsActive && type != EntryType.Withdrawal)
                    throw new StakeholderDomainException($"{s.Name} is inactive; only withdrawals can be entered.");
                var account = await AccountAsync(s.Id);

                var code = (dto.AccountCode ?? "").Trim();
                if (_accounting is not null && code.Length > 0)
                    code = (await AccountsAsync(type)).FirstOrDefault(a => string.Equals(a.Code, code, StringComparison.OrdinalIgnoreCase))?.Code
                           ?? throw new StakeholderDomainException(type == EntryType.Opening
                               ? $"Account {code} cannot be used for the other side of an opening balance."
                               : $"Account {code} is not an active cash or bank account.");
                var input = new EntryInput(dto.EntryDate, dto.Amount, code, dto.Method, dto.Reference, dto.Notes, dto.Use, dto.Months);
                StakeholderShared.CheckPlan(account, type, input, today);

                if (entry is null)
                {
                    if (type == EntryType.Opening && await _uow.StakeholderEntries.ExistsAsync(e => e.AccountId == account.Id && e.Type == EntryType.Opening
                            && (e.Status == EntryStatus.Draft || e.Status == EntryStatus.Posted)))
                        throw new StakeholderDomainException("This stakeholder already has an opening balance.");
                    var prefix = type switch { EntryType.Opening => "OPN", EntryType.Withdrawal => "WDR", _ => "DEP" };
                    entry = StakeholderEntry.Create(await StakeholderShared.NextNumberAsync(_uow, prefix, today.Year, by), type, s.Id, account.Id, input, today, by);
                    await _uow.StakeholderEntries.AddAsync(entry);
                }
                else entry.Update(input, today, by);
                await _uow.SaveChangesAsync();
                if (slip is not null)
                {
                    if (await _uow.EntrySlips.Query().FirstOrDefaultAsync(x => x.EntryId == entry.Id) is { } old) old.Replace(slip.FileName, slip.Content, by);
                    else await _uow.EntrySlips.AddAsync(EntrySlip.Create(entry.Id, slip.FileName, slip.Content, by));
                    await _uow.SaveChangesAsync();
                }
                return entry.Id;
            });
        }

        // ================================================================== posting

        /// <summary>The balance may never go below zero on any day, and an opening balance comes before everything else.</summary>
        private static void CheckHistory(IEnumerable<StakeholderEntry> posted, string refusal)
        {
            var list = StakeholderShared.Ordered(posted).ToList();
            var opening = list.FirstOrDefault(e => e.Type == EntryType.Opening);
            if (opening is not null && list.FirstOrDefault(e => e.Type != EntryType.Opening && e.EntryDate < opening.EntryDate) is { } early)
                throw new StakeholderDomainException($"The opening balance is dated {opening.EntryDate:dd MMM yyyy} and stands for everything before it, but {early.Number} is dated {early.EntryDate:dd MMM yyyy}. Correct one of the dates.");
            var balance = 0m;
            foreach (var e in list)
            {
                balance += e.Signed;
                if (balance < 0) throw new StakeholderDomainException($"{refusal} The balance on {e.EntryDate:dd MMM yyyy} would be {balance:N2}.");
            }
        }

        public async Task PostAsync(int id)
        {
            var by = _user.UserName;
            await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                var entry = await LoadAsync(id);
                _user.Require(PostPermission(entry.Type));
                var account = await AccountAsync(entry.StakeholderId);
                StakeholderShared.CheckPlan(account, entry.Type, new EntryInput(entry.EntryDate, entry.Amount, entry.AccountCode, entry.Method, null, null, entry.Use, entry.Months), DateTime.Today);
                CheckHistory((await PostedAsync(account.Id)).Append(entry), "There is not enough money for this withdrawal.");
                entry.MarkPosted(by, DateTime.UtcNow);
                account.Touch(by);   // renews its row version: two posts at the same moment cannot both pass the balance check
                await _uow.SaveChangesAsync();
                await SendAsync(entry);   // a refusal by Accounting undoes the posting
                return entry.Id;
            });
        }

        public async Task SendToAccountingAsync(int id)
        {
            var entry = await LoadAsync(id);
            _user.Require(PostPermission(entry.Type));
            if (_accounting is null) throw new StakeholderDomainException("Accounting is not available.");
            if (entry.Status != EntryStatus.Posted) throw new StakeholderDomainException("Only a posted entry is sent to Accounting.");
            await SendAsync(entry);
        }

        public static SystemVoucherRequest BuildJournal(StakeholderEntry e, Stakeholder s, string depositAccount)
        {
            var who = $"{s.Code} {s.Name}";
            var text = e.Type switch
            {
                EntryType.Opening => $"Opening balance of stakeholder {who}",
                EntryType.Withdrawal => $"Withdrawal by stakeholder {who}",
                _ => $"Deposit from stakeholder {who}"
            };
            var narration = $"{e.Number}: {text}" + (e.Reference is null ? "" : $" ({e.Reference})");
            if (narration.Length > 250) narration = narration[..247] + "...";
            var line = text.Length > 250 ? text[..250] : text;
            var (debit, credit) = e.Type == EntryType.Withdrawal ? (depositAccount, e.AccountCode) : (e.AccountCode, depositAccount);
            return new SystemVoucherRequest(Module, Key(e.Id), e.EntryDate, e.Number, narration,
                new[] { new SystemVoucherLine(debit, e.Amount, 0, line), new SystemVoucherLine(credit, 0, e.Amount, line) });
        }

        private async Task SendAsync(StakeholderEntry entry)
        {
            if (_accounting is null) return;
            var deposits = (await SettingsAsync())?.DepositAccount;
            if (string.IsNullOrWhiteSpace(deposits))
                throw new StakeholderDomainException("The account for stakeholder deposits is not set. Choose it under Stakeholders > Settings.");
            try
            {
                await _accounting.CreateDraftJournalAsync(BuildJournal(entry, await StakeholderAsync(entry.StakeholderId), deposits));
            }
            catch (AccountingRejectedException ex) when (ex.Message.Contains("permission", StringComparison.OrdinalIgnoreCase))
            {
                throw new StakeholderDomainException("Posting sends a journal to Accounting, so it also needs the Accounting permission to create vouchers. Ask an administrator, or leave it as a draft for someone who has it.");
            }
            catch (AccountingRejectedException ex)
            {
                throw new StakeholderDomainException($"Accounting refused the entry: {ex.Message}");
            }
        }

        private async Task<SystemVoucherResult?> FindVoucherAsync(int id) =>
            _accounting is not null && (await _accounting.FindAsync(Module, new[] { Key(id) })).TryGetValue(Key(id), out var v) ? v : null;

        public async Task CancelAsync(int id, string? reason)
        {
            _user.Require(StakeholderPermissions.EntryManage);
            await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                (await LoadAsync(id)).Cancel(reason, _user.UserName);
                await _uow.SaveChangesAsync();
                return id;
            });
        }

        public async Task ReverseAsync(int id, string? reason)
        {
            await StakeholderShared.InTransactionAsync(_uow, async () =>
            {
                var entry = await LoadAsync(id);
                _user.Require(PostPermission(entry.Type));
                if (await FindVoucherAsync(id) is { } v && v.Status != "Reversed")
                    throw new StakeholderDomainException(v.Status == "Posted"
                        ? $"Accounting has posted this {TypeName(entry.Type)} (voucher {v.VoucherNo}). Reverse that voucher in Accounting first."
                        : $"Accounting has a voucher for this {TypeName(entry.Type)} that is not posted (status {v.Status}). Delete it in Accounting first.");
                var account = await AccountAsync(entry.StakeholderId);
                entry.MarkReversed(reason, _user.UserName);
                CheckHistory((await PostedAsync(account.Id)).Where(e => e.Id != id), $"This {TypeName(entry.Type)} cannot be reversed: some of its money was withdrawn.");
                account.Touch(_user.UserName);
                await _uow.SaveChangesAsync();
                return id;
            });
        }
    }
}
