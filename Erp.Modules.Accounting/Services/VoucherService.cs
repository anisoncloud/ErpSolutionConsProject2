using Erp.Core.Contracts.Accounting;
using Erp.Modules.Accounting.DTOs;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.MappingDto;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.Accounting.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Accounting.Services
{
    public interface IVoucherService
    {
        Task<VoucherListDto> SearchAsync(VoucherSearchDto criteria);
        Task<VoucherDetailDto?> GetAsync(int id);
        /// <summary>The voucher shaped for its entry form (cash vouchers come back as cash account + counter lines).</summary>
        Task<VoucherSaveDto?> GetForEditAsync(int id);
        /// <summary>Accounts that may be chosen on a voucher line (active, postable, not control accounts).</summary>
        Task<List<AccountNodeDto>> GetPostingAccountsAsync();
        Task<int> SaveDraftAsync(VoucherSaveDto dto);
        Task DeleteDraftAsync(int id);
        Task SubmitAsync(int id);
        Task ApproveAsync(int id, string? comment);
        Task RejectAsync(int id, string? reason);
        /// <summary>Shows the ledger effect and any blocking problems without changing anything.</summary>
        Task<VoucherPreviewDto> PreviewAsync(int id);
        Task PostAsync(int id);
        /// <summary>Posts a mirror voucher and marks the original reversed. Returns the reversal voucher id.</summary>
        Task<int> ReverseAsync(int id, DateTime? date, string? reason);
        /// <summary>
        /// Creates, approves and posts the year-end closing voucher. The caller (year-end closing) must already be inside a transaction
        /// and shows the user the entries beforehand; the approval is recorded as a system approval of that confirmed closing.
        /// </summary>
        Task<int> PostYearEndClosingAsync(DateTime date, string narration, IReadOnlyList<VoucherLineInput> lines);
    }

    public class VoucherService : IVoucherService
    {
        private const string Entity = "Voucher";
        private readonly IAccountingUnitOfWork _uow;
        private readonly IAccountingUserContext _user;
        private readonly IAuditService _audit;
        private readonly PartyPosting _party;
        private readonly ITaxPolicy _taxPolicy;
        private readonly IAccountingEventPublisher _events;

        public VoucherService(IAccountingUnitOfWork uow, IAccountingUserContext user, IAuditService audit, ITaxPolicy taxPolicy,
            IAccountingEventPublisher events)
        {
            _events = events;
            _taxPolicy = taxPolicy;
            _uow = uow;
            _user = user;
            _audit = audit;
            _party = new PartyPosting(uow, user);
        }

        public async Task<VoucherListDto> SearchAsync(VoucherSearchDto criteria)
        {
            var (items, total) = await _uow.Vouchers.SearchAsync(_user.CompanyId, criteria);
            return new VoucherListDto { Items = items, Total = total, Criteria = criteria };
        }

        public async Task<VoucherDetailDto?> GetAsync(int id)
        {
            var voucher = await _uow.Vouchers.GetWithLinesAsync(id, _user.CompanyId);
            var dto = voucher?.ToDetailDto();
            if (voucher is null || dto is null) return null;
            await _party.FillDetailAsync(voucher, dto);
            dto.History = (await _uow.ApprovalRecords.FindAsync(r => r.VoucherId == id))
                .OrderBy(r => r.ActedAt).ThenBy(r => r.Id)
                .Select(r => new ApprovalRecordDto { Action = r.Action, ActedBy = r.ActedBy, ActedAt = r.ActedAt, Comment = r.Comment })
                .ToList();
            return dto;
        }

        public async Task<VoucherSaveDto?> GetForEditAsync(int id)
        {
            var detail = await GetAsync(id);
            if (detail is null) return null;
            var stored = detail.Lines.Select(l => new VoucherLineInput(l.AccountId, l.Debit, l.Credit, l.Narration, l.CostCenter, l.PartyId,
                TaxCodeId: l.TaxCodeId, IsTaxLine: l.IsTaxLine)).ToList();
            if (PartyVoucherRules.Split(stored) is { } p)
            {
                // customer/supplier voucher: the receivable/payable line becomes the party, the other lines the counters
                detail.PartyId = p.PartyId;
                var taxIds = stored.Where(l => l.IsTaxLine && l.TaxCodeId != null).Select(l => l.TaxCodeId!.Value).ToList();
                if (taxIds.Count > 0)
                    detail.WithholdingCodeId = (await _uow.TaxCodes.FindAsync(t => taxIds.Contains(t.Id))).FirstOrDefault(t => t.IsDeduction)?.Id;
                if (PartyVoucherRules.CanSettle(detail.VoucherType))
                {
                    detail.CashAccountId = p.OtherAccountId ?? 0;
                    detail.Lines = new();
                }
                else
                {
                    detail.Lines = p.Counters.Select(c => new VoucherLineDto
                        { AccountId = c.AccountId, Amount = c.Amount, Narration = c.Narration, CostCenter = c.CostCenter, TaxCodeId = c.TaxCodeId }).ToList();
                }
                return detail;
            }
            if (CashVoucherRules.IsCashVoucher(detail.VoucherType))
            {
                var split = CashVoucherRules.Split(detail.VoucherType,
                    detail.Lines.Select(l => new VoucherLineInput(l.AccountId, l.Debit, l.Credit, l.Narration, l.CostCenter)));
                if (split is { } s)
                {
                    detail.CashAccountId = s.CashAccountId;
                    detail.Lines = s.Counters.Select(c => new VoucherLineDto
                        { AccountId = c.AccountId, Amount = c.Amount, Narration = c.Narration, CostCenter = c.CostCenter }).ToList();
                }
            }
            return detail;
        }

        public async Task<List<AccountNodeDto>> GetPostingAccountsAsync() =>
            (await _uow.Accounts.ListAsync(_user.CompanyId))
                .Where(a => a.CanReceivePostings && !a.IsControlAccount)
                .OrderBy(a => a.Code, StringComparer.Ordinal)
                .Select(a => a.ToNodeDto()).ToList();

        public async Task<int> SaveDraftAsync(VoucherSaveDto dto)
        {
            if (dto.VoucherType == VoucherType.YearEndClosing)
                throw new AccountingDomainException("Year-end closing vouchers are created by the year-end closing process only.");
            List<VoucherLineInput> lines;
            Party? party = null;
            var partyAmount = 0m;
            if (PartyVoucherRules.IsPartyDocument(dto.VoucherType))
            {
                party = await _party.RequirePartyAsync(dto.PartyId, dto.VoucherType);
                var counters = (dto.Lines ?? new()).Select(l => new CounterLine(l.AccountId, l.Amount, l.Narration, l.CostCenter, l.TaxCodeId)).ToList();
                var due = dto.DueDate ?? party.DueDateFor(dto.VoucherDate);
                if (due.Date < dto.VoucherDate.Date) throw new AccountingDomainException("The due date cannot be before the document date.");
                var taxes = dto.ChargedTaxes is { } charged
                    ? await ChargedTaxesAsync(dto.VoucherType, dto.VoucherDate, counters, charged, dto.WithholdingCodeId)
                    : await ComputeTaxesAsync(dto.VoucherType, dto.VoucherDate, counters, dto.WithholdingCodeId);
                lines = PartyVoucherRules.Build(dto.VoucherType, party.Id, party.ControlAccountId, due, counters, taxes).ToList();
                var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
                PartyVoucherRules.ValidateCounters(counters.Select(c => accounts.TryGetValue(c.AccountId, out var a) ? a
                    : throw new AccountingDomainException("An account on the voucher was not found.")).ToList());
                partyAmount = lines[0].Debit + lines[0].Credit; // what the party owes after tax
            }
            else if (PartyVoucherRules.CanSettle(dto.VoucherType) && dto.PartyId > 0)
            {
                party = await _party.RequirePartyAsync(dto.PartyId, dto.VoucherType);
                partyAmount = dto.PartyAmount;
                lines = PartyVoucherRules.BuildSettlement(dto.VoucherType, dto.CashAccountId, party.Id, party.ControlAccountId, partyAmount).ToList();
                var cash = (await _uow.Accounts.ListAsync(_user.CompanyId)).FirstOrDefault(a => a.Id == dto.CashAccountId)
                           ?? throw new AccountingDomainException("The cash/bank account was not found.");
                if (!cash.IsCashAccount && !cash.IsBankAccount)
                    throw new AccountingDomainException($"'{cash.Code} {cash.Name}' is not a cash or bank account.");
            }
            else if (CashVoucherRules.IsCashVoucher(dto.VoucherType))
            {
                var counters = (dto.Lines ?? new()).Select(l => new CounterLine(l.AccountId, l.Amount, l.Narration, l.CostCenter)).ToList();
                lines = CashVoucherRules.Build(dto.VoucherType, dto.CashAccountId, counters).ToList();
                var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
                if (!accounts.TryGetValue(dto.CashAccountId, out var cash))
                    throw new AccountingDomainException("The cash/bank account was not found.");
                var counterAccounts = new List<Account>();
                foreach (var c in counters)
                    counterAccounts.Add(accounts.TryGetValue(c.AccountId, out var a) ? a
                        : throw new AccountingDomainException("An account on the voucher was not found."));
                CashVoucherRules.ValidateAccounts(dto.VoucherType, cash, counterAccounts);
            }
            else
            {
                lines = (dto.Lines ?? new()).Select(l =>
                    new VoucherLineInput(l.AccountId, l.Debit, l.Credit, l.Narration, l.CostCenter)).ToList();
            }
            await EnsureAccountsPostableAsync(lines);

            if (dto.Id == 0)
            {
                var voucher = Voucher.Create(_user.CompanyId, dto.VoucherType, dto.VoucherDate, dto.Reference, dto.Narration,
                    dto.CurrencyCode, dto.ExchangeRate, lines, _user.UserName);
                if (dto.ChargedTaxes is not null || dto.LockToSource) voucher.LockToSource();
                await _uow.Vouchers.AddAsync(voucher);
                await _uow.SaveChangesAsync(); // need the generated Id for the audit row
                await _audit.LogAsync("Create", Entity, voucher.Id, after: Snapshot(voucher));
                if (party != null && CanAllocate(dto.VoucherType)) await _party.SyncAllocationsAsync(voucher, party, partyAmount, dto.Allocations);
                await _uow.SaveChangesAsync();
                return voucher.Id;
            }

            var existing = await _uow.Vouchers.GetWithLinesAsync(dto.Id, _user.CompanyId)
                           ?? throw new AccountingDomainException("Voucher not found.");
            if (existing.VoucherType != dto.VoucherType)
                throw new AccountingDomainException("The voucher type cannot be changed after the voucher is created.");
            var before = Snapshot(existing);
            existing.UpdateDraft(dto.VoucherDate, dto.Reference, dto.Narration, dto.CurrencyCode, dto.ExchangeRate, lines, _user.UserName);
            await _audit.LogAsync("Update", Entity, existing.Id, before, Snapshot(existing));
            if (party != null && CanAllocate(dto.VoucherType)) await _party.SyncAllocationsAsync(existing, party, partyAmount, dto.Allocations);
            await _uow.SaveChangesAsync();
            return existing.Id;
        }

        public async Task DeleteDraftAsync(int id)
        {
            var voucher = await _uow.Vouchers.GetWithLinesAsync(id, _user.CompanyId)
                          ?? throw new AccountingDomainException("Voucher not found.");
            voucher.EnsureCanDelete();
            await _party.DiscardDraftAllocationsAsync(id);
            var before = Snapshot(voucher);
            voucher.IsDeleted = true;
            voucher.UpdatedBy = _user.UserName;
            voucher.UpdatedAt = DateTime.UtcNow;
            await _audit.LogAsync("Delete", Entity, id, before);
            await _uow.SaveChangesAsync();
        }

        public async Task SubmitAsync(int id)
        {
            _user.Require(AccountingPermissions.VoucherCreate, AccountingPermissions.VoucherEdit);
            var voucher = await LoadAsync(id);
            await EnsureAccountsPostableAsync(voucher.Lines.Select(l => new VoucherLineInput(l.AccountId, l.Debit, l.Credit, PartyId: l.PartyId)));
            voucher.Submit(_user.UserName);
            await Record(voucher, "Submitted", null);
            await _uow.SaveChangesAsync();
        }

        public async Task ApproveAsync(int id, string? comment)
        {
            _user.Require(AccountingPermissions.VoucherApprove);
            var voucher = await LoadAsync(id);
            voucher.Approve(_user.UserName, _user.HasPermission(AccountingPermissions.VoucherSelfApprove));
            await Record(voucher, "Approved", comment);
            await _uow.SaveChangesAsync();
        }

        public async Task RejectAsync(int id, string? reason)
        {
            _user.Require(AccountingPermissions.VoucherApprove);
            var voucher = await LoadAsync(id);
            voucher.Reject(_user.UserName, reason);
            await Record(voucher, "Rejected", reason);
            await _uow.SaveChangesAsync();
        }

        public async Task<VoucherPreviewDto> PreviewAsync(int id)
        {
            var voucher = await LoadAsync(id);
            var preview = new VoucherPreviewDto
            {
                VoucherId = id, TotalDebit = voucher.TotalDebit, TotalCredit = voucher.TotalCredit,
                Entries = voucher.ToDetailDto().Lines
            };
            if (voucher.Status != VoucherStatus.Approved)
                preview.Errors.Add($"The voucher is {voucher.Status}; only an approved voucher can be posted.");
            var (period, errors) = await CheckPostingAsync(voucher);
            preview.Errors.AddRange(errors);
            if (period != null)
            {
                preview.PeriodName = period.Name;
                var seq = await FindSequenceAsync(voucher.CompanyId, voucher.VoucherType, period.FiscalYearId);
                var year = await _uow.FiscalYears.GetByIdAsync(period.FiscalYearId);
                if (year != null)
                    preview.NextVoucherNo = VoucherSequence.Format(voucher.VoucherType, year.Name,
                        await LastUsedNumberAsync(voucher.CompanyId, voucher.VoucherType, year.Name, seq?.LastNumber ?? 0) + 1);
            }
            return preview;
        }

        public async Task PostAsync(int id)
        {
            _user.Require(AccountingPermissions.VoucherPost);
            await RunPostingAsync(async () =>
            {
                var voucher = await LoadAsync(id);
                await PostVoucherAsync(voucher, "Posted", null);
                return voucher.Id;
            });
            await PublishPostedAsync(await LoadAsync(id));
        }

        public async Task<int> PostYearEndClosingAsync(DateTime date, string narration, IReadOnlyList<VoucherLineInput> lines)
        {
            _user.Require(AccountingPermissions.YearClose);
            var voucher = Voucher.Create(_user.CompanyId, VoucherType.YearEndClosing, date, null, narration, "BDT", 1m, lines, _user.UserName);
            await _uow.Vouchers.AddAsync(voucher);
            await _uow.SaveChangesAsync(); // ids for the voucher and its lines
            await _audit.LogAsync("Create", Entity, voucher.Id, after: Snapshot(voucher));
            voucher.Submit(_user.UserName);
            await Record(voucher, "Submitted", "Year-end closing");
            voucher.Approve(_user.UserName, allowSelfApproval: true);
            await Record(voucher, "Approved", "System approval: the closing entries were previewed and confirmed by the user");
            await PostVoucherAsync(voucher, "Posted", "Year-end closing");
            return voucher.Id;
        }

        private Task PublishPostedAsync(Voucher v) => _events.PublishAsync(new VoucherPosted(
            v.Id, v.VoucherNo ?? string.Empty, v.VoucherType.ToString(), v.VoucherDate, v.TotalDebit, v.CompanyId, v.SourceModule, v.SourceKey, v.PostedBy, DateTime.UtcNow));

        public async Task<int> ReverseAsync(int id, DateTime? date, string? reason)
        {
            _user.Require(AccountingPermissions.VoucherReverse);
            if (string.IsNullOrWhiteSpace(reason)) throw new AccountingDomainException("A reason is required to reverse a voucher.");
            var mirrorId = await RunPostingAsync(async () =>
            {
                var original = await LoadAsync(id);
                if (original.VoucherType == VoucherType.YearEndClosing)
                    throw new AccountingDomainException("A year-end closing voucher cannot be reversed.");
                await _party.EnsureReversibleAsync(original);
                var mirror = original.CreateReversal(date ?? DateTime.Today, reason, _user.UserName);
                await _uow.Vouchers.AddAsync(mirror);
                await _uow.SaveChangesAsync(); // ids for the mirror and its lines
                await PostVoucherAsync(mirror, "Posted (reversal)", $"Reverses {original.VoucherNo}");
                await _party.SettleReversalAsync(original, mirror);
                original.MarkReversed(mirror.Id, _user.UserName);
                await Record(original, "Reversed", $"{reason.Trim()} (by {mirror.VoucherNo})");
                return mirror.Id;
            });
            var reversed = await LoadAsync(id);
            var reversal = await LoadAsync(mirrorId);
            await _events.PublishAsync(new VoucherReversed(reversed.Id, reversed.VoucherNo ?? string.Empty, reversal.Id, reversal.VoucherNo ?? string.Empty,
                reason.Trim(), reversed.CompanyId, reversed.SourceModule, reversed.SourceKey, _user.UserName, DateTime.UtcNow));
            return mirrorId;
        }

        // ---- posting engine ----

        /// <summary>Numbers the voucher, writes ledger entries and marks accounts used. Runs inside the transaction of <see cref="RunPostingAsync{T}"/>.</summary>
        private async Task PostVoucherAsync(Voucher voucher, string action, string? comment)
        {
            if (voucher.Status != VoucherStatus.Approved)
                throw new AccountingDomainException($"Only an approved voucher can be posted (current: {voucher.Status}).");
            var (period, errors) = await CheckPostingAsync(voucher);
            if (errors.Count > 0) throw new AccountingDomainException(string.Join(" ", errors));

            var year = await _uow.FiscalYears.GetByIdAsync(period!.FiscalYearId)
                       ?? throw new AccountingDomainException("The fiscal year of the period was not found.");
            var seq = await FindSequenceAsync(voucher.CompanyId, voucher.VoucherType, year.Id);
            if (seq is null)
            {
                seq = VoucherSequence.Create(voucher.CompanyId, voucher.VoucherType, year.Id);
                await _uow.VoucherSequences.AddAsync(seq);
            }
            seq.SkipTo(await LastUsedNumberAsync(voucher.CompanyId, voucher.VoucherType, year.Name, seq.LastNumber));
            var number = VoucherSequence.Format(voucher.VoucherType, year.Name, seq.Next());

            var before = Snapshot(voucher);
            voucher.MarkPosted(number, period.Id, _user.UserName);

            var accounts = (await _uow.Accounts.ListAsync(voucher.CompanyId)).ToDictionary(a => a.Id);
            foreach (var line in voucher.Lines)
            {
                await _uow.LedgerEntries.AddAsync(LedgerEntry.From(voucher, line, period.Id, _user.UserName));
                accounts[line.AccountId].MarkHasPostings();
            }
            await _party.OnPostedAsync(voucher);
            await Record(voucher, action, comment);
            await _audit.LogAsync("Post", Entity, voucher.Id, before, Snapshot(voucher));
        }

        /// <summary>Everything that must be true before posting, returned as messages instead of thrown.</summary>
        private async Task<(FiscalPeriod? Period, List<string> Errors)> CheckPostingAsync(Voucher voucher)
        {
            var errors = new List<string>();
            try { voucher.EnsureBalanced(); } catch (AccountingDomainException ex) { errors.Add(ex.Message); }
            try { await EnsureAccountsPostableAsync(voucher.Lines.Select(l => new VoucherLineInput(l.AccountId, l.Debit, l.Credit, PartyId: l.PartyId))); }
            catch (AccountingDomainException ex) { errors.Add(ex.Message); }
            errors.AddRange(await _party.CheckAsync(voucher));

            var period = await _uow.FiscalPeriods.FindForDateAsync(voucher.CompanyId, voucher.VoucherDate);
            if (period is null)
                errors.Add($"No fiscal period covers {voucher.VoucherDate:yyyy-MM-dd}. Create the fiscal year first.");
            else if (!period.AllowsPosting(_user.HasPermission(AccountingPermissions.PeriodReopen)))
                errors.Add($"Period {period.Name} is {period.Status}; posting is not allowed.");
            return (period, errors);
        }

        private Task<VoucherSequence?> FindSequenceAsync(int? companyId, VoucherType type, int fiscalYearId) =>
            _uow.VoucherSequences.FirstOrDefaultAsync(s => s.CompanyId == companyId && s.VoucherType == type && s.FiscalYearId == fiscalYearId);

        /// <summary>
        /// The counter's last number, moved past any that vouchers already carry. The counter belongs to the fiscal year but the number is
        /// written with the year's name, so two years with one name (or a counter that fell behind) would otherwise give a number twice.
        /// </summary>
        private async Task<int> LastUsedNumberAsync(int? companyId, VoucherType type, string yearName, int last)
        {
            while (true)
            {
                var next = VoucherSequence.Format(type, yearName, last + 1);
                if (!await _uow.Vouchers.ExistsAsync(v => v.CompanyId == companyId && v.VoucherType == type && v.VoucherNo == next && !v.IsDeleted))
                    return last;
                last++;
            }
        }

        /// <summary>One transaction per posting. A concurrent poster hitting the same sequence loses and is asked to retry, so numbers stay gap-free.</summary>
        private async Task<T> RunPostingAsync<T>(Func<Task<T>> work)
        {
            try { return await _uow.ExecuteInTransactionAsync(work); }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_VoucherSequence") == true
                || ex.InnerException?.Message.Contains("IX_Voucher_CompanyId_VoucherType_VoucherNo") == true)
            {
                throw new AccountingDomainException("Another posting was in progress. Nothing was posted; please try again.");
            }
        }

        private async Task<IReadOnlyList<TaxResult>> ComputeTaxesAsync(VoucherType type, DateTime date, IReadOnlyList<CounterLine> counters, int? withholdingId)
        {
            var ids = counters.Where(c => c.TaxCodeId != null).Select(c => c.TaxCodeId!.Value).ToList();
            if (withholdingId is int w) ids.Add(w);
            if (ids.Count == 0) return Array.Empty<TaxResult>();
            var codes = (await _uow.TaxCodes.FindAsync(t => ids.Contains(t.Id) && !t.IsDeleted && t.CompanyId == _user.CompanyId)).ToDictionary(t => t.Id);
            TaxCode Get(int id) => codes.TryGetValue(id, out var c) ? c : throw new AccountingDomainException("A tax code on the voucher was not found.");
            return TaxCalculator.Compute(_taxPolicy, type, date,
                counters.Select(c => (c.Amount, c.TaxCodeId is int id ? Get(id) : null)).ToList(),
                withholdingId is int wid ? Get(wid) : null);
        }

        private async Task<IReadOnlyList<TaxResult>> ChargedTaxesAsync(VoucherType type, DateTime date, IReadOnlyList<CounterLine> counters,
            IReadOnlyList<ChargedTaxDto> charged, int? withholdingId)
        {
            if (withholdingId is not null) throw new AccountingDomainException("A document with VAT as charged cannot also carry a withholding.");
            if (!PartyVoucherRules.IsPartyDocument(type)) throw new AccountingDomainException("Only a customer or supplier document carries VAT.");
            var ids = charged.Select(c => c.TaxCodeId).ToList();
            var codes = (await _uow.TaxCodes.FindAsync(t => ids.Contains(t.Id) && !t.IsDeleted && t.CompanyId == _user.CompanyId)).ToDictionary(t => t.Id);
            var items = charged.Select(c => new ChargedTax(
                codes.TryGetValue(c.TaxCodeId, out var code) ? code : throw new AccountingDomainException("A tax code on the voucher was not found."),
                c.Base, c.Amount, c.RatePercent)).ToList();
            return TaxCalculator.Charged(_taxPolicy, type, date, counters.Select(c => (c.Amount, c.TaxCodeId)).ToList(), items);
        }

        /// <summary>Credits (receipt, payment, credit/debit note) can be allocated to invoices or bills.</summary>
        private static bool CanAllocate(VoucherType type) =>
            type is VoucherType.Receipt or VoucherType.Payment or VoucherType.SalesCreditNote or VoucherType.PurchaseDebitNote;

        private async Task<Voucher> LoadAsync(int id) =>
            await _uow.Vouchers.GetWithLinesAsync(id, _user.CompanyId) ?? throw new AccountingDomainException("Voucher not found.");

        private async Task Record(Voucher voucher, string action, string? comment)
        {
            await _uow.ApprovalRecords.AddAsync(ApprovalRecord.Create(voucher.Id, action, _user.UserName,
                string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()));
            await _audit.LogAsync(action, Entity, voucher.Id, after: new { voucher.Status, voucher.VoucherNo });
        }

        /// <summary>Every line must hit an existing, active, postable account of this company; control accounts are system-only.</summary>
        private async Task EnsureAccountsPostableAsync(IEnumerable<VoucherLineInput> lines)
        {
            var accounts = (await _uow.Accounts.ListAsync(_user.CompanyId)).ToDictionary(a => a.Id);
            var lineNo = 0;
            foreach (var line in lines)
            {
                lineNo++;
                if (!accounts.TryGetValue(line.AccountId, out var account))
                    throw new AccountingDomainException($"Line {lineNo}: the account was not found.");
                if (line.PartyId is int partyId)
                {
                    // the receivable/payable line must be the party's own control account
                    var owner = await _uow.Parties.GetAsync(partyId, _user.CompanyId)
                                ?? throw new AccountingDomainException($"Line {lineNo}: the customer/supplier was not found.");
                    if (owner.ControlAccountId != account.Id)
                        throw new AccountingDomainException($"Line {lineNo}: {owner.Name} posts to '{owner.ControlAccount?.Code} {owner.ControlAccount?.Name}'.");
                    if (!account.CanReceivePostings)
                        throw new AccountingDomainException($"Line {lineNo}: '{account.Code} {account.Name}' is inactive or does not allow postings.");
                    continue;
                }
                if (account.IsGroup)
                    throw new AccountingDomainException($"Line {lineNo}: '{account.Code} {account.Name}' is a group account and cannot be posted to.");
                if (!account.CanReceivePostings)
                    throw new AccountingDomainException($"Line {lineNo}: '{account.Code} {account.Name}' is inactive or does not allow postings.");
                if (account.IsControlAccount)
                    throw new AccountingDomainException($"Line {lineNo}: '{account.Code} {account.Name}' is a control account and can only be posted by the system.");
            }
        }

        private static object Snapshot(Voucher v) => new
        {
            v.VoucherType, v.VoucherDate, v.Reference, v.Narration, v.CurrencyCode, v.ExchangeRate, v.Status,
            Lines = v.Lines.OrderBy(l => l.LineNo).Select(l => new { l.AccountId, l.Debit, l.Credit, l.Narration, l.CostCenter })
        };
    }
}
