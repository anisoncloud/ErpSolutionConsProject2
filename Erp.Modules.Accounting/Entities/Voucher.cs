using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>One line as supplied by a caller, before it becomes a <see cref="VoucherLine"/>.</summary>
    public record VoucherLineInput(int AccountId, decimal Debit, decimal Credit, string? Narration = null, string? CostCenter = null,
        int? PartyId = null, DateTime? DueDate = null,
        int? TaxCodeId = null, decimal? TaxBase = null, decimal? TaxRate = null, bool IsTaxLine = false);

    /// <summary>
    /// Voucher aggregate (header + lines). Double-entry and immutability rules live here so no caller can bypass them:
    /// at least two lines, each strictly one-sided and positive, total debit == total credit,
    /// and lines can only change while the voucher is a draft (or was sent back).
    /// Workflow transitions (submit/approve/post/reverse) are added with the posting engine.
    /// </summary>
    public class Voucher : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public VoucherType VoucherType { get; private set; }
        /// <summary>Assigned at posting (gap-free per type and fiscal year). Null while the voucher is not posted.</summary>
        public string? VoucherNo { get; private set; }
        public DateTime VoucherDate { get; private set; }
        public int? FiscalPeriodId { get; private set; }
        public string? Reference { get; private set; }
        /// <summary>Set when another module proposed the voucher; (SourceModule, SourceKey) is unique so the proposal is idempotent.</summary>
        public string? SourceModule { get; private set; }
        public string? SourceKey { get; private set; }
        /// <summary>
        /// Made by another module and kept equal to its document there (a Sales invoice with its VAT as charged, a Sales receipt), so it
        /// cannot be edited in Accounting: delete the draft and send it again from its module. It is approved, posted and reversed as usual.
        /// </summary>
        public bool LockedToSource { get; private set; }
        public string? Narration { get; private set; }
        public string CurrencyCode { get; private set; } = "BDT";
        public decimal ExchangeRate { get; private set; } = 1m;
        public VoucherStatus Status { get; private set; } = VoucherStatus.Draft;
        public int? ReversesVoucherId { get; private set; }
        public int? ReversedByVoucherId { get; private set; }
        public string? SubmittedBy { get; private set; }
        public DateTime? SubmittedAt { get; private set; }
        public string? ApprovedBy { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public string? RejectionReason { get; private set; }
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public ICollection<VoucherLine> Lines { get; private set; } = new List<VoucherLine>();

        private Voucher() { }

        public decimal TotalDebit => Lines.Sum(l => l.Debit);
        public decimal TotalCredit => Lines.Sum(l => l.Credit);
        /// <summary>Debit minus credit; the "Difference" indicator. Zero for any valid voucher.</summary>
        public decimal Difference => TotalDebit - TotalCredit;

        public bool IsEditable => Status is VoucherStatus.Draft or VoucherStatus.Rejected;

        /// <summary>A draft can be deleted even when it is locked to another module's document and so cannot be edited.</summary>
        public bool IsDeletable => Status == VoucherStatus.Draft;

        public static Voucher Create(int? companyId, VoucherType type, DateTime date, string? reference, string? narration,
            string currencyCode, decimal exchangeRate, IEnumerable<VoucherLineInput> lines, string? createdBy)
        {
            var voucher = new Voucher { CompanyId = companyId, VoucherType = type, CreatedBy = createdBy };
            voucher.SetHeader(date, reference, narration, currencyCode, exchangeRate);
            voucher.SetLines(lines);
            return voucher;
        }

        /// <summary>Replaces header and lines of a draft (or rejected) voucher. A rejected voucher returns to draft.</summary>
        public void UpdateDraft(DateTime date, string? reference, string? narration, string currencyCode,
            decimal exchangeRate, IEnumerable<VoucherLineInput> lines, string? updatedBy)
        {
            EnsureEditable();
            if (LockedToSource)
                throw new AccountingDomainException($"This voucher was made by {SourceModule ?? "another module"} and must match its document there, so it cannot be changed here. Delete the draft and send it again from {SourceModule ?? "that module"}.");
            SetHeader(date, reference, narration, currencyCode, exchangeRate);
            SetLines(lines);
            Status = VoucherStatus.Draft;
            UpdatedBy = updatedBy;
            UpdatedAt = DateTime.UtcNow;
        }

        /// <summary>Draft to pending approval. The voucher must already balance.</summary>
        public void Submit(string? by)
        {
            if (Status != VoucherStatus.Draft)
                throw new AccountingDomainException($"Only a draft can be submitted (current: {Status}).");
            EnsureBalanced();
            Status = VoucherStatus.PendingApproval;
            SubmittedBy = by; SubmittedAt = DateTime.UtcNow; RejectionReason = null;
            Touch(by);
        }

        public void LockToSource() => LockedToSource = true;

        /// <summary>Maker-checker: the person who created the voucher cannot approve it unless explicitly allowed.</summary>
        public void SetSource(string module, string key)
        {
            if (string.IsNullOrWhiteSpace(module) || module.Trim().Length > 50) throw new AccountingDomainException("The source module is required (up to 50 characters).");
            if (string.IsNullOrWhiteSpace(key) || key.Trim().Length > 100) throw new AccountingDomainException("The source key is required (up to 100 characters).");
            if (SourceModule != null) throw new AccountingDomainException("The source of a voucher cannot be changed.");
            SourceModule = module.Trim();
            SourceKey = key.Trim();
        }

        public void Approve(string? by, bool allowSelfApproval)
        {
            if (Status != VoucherStatus.PendingApproval)
                throw new AccountingDomainException($"Only a pending voucher can be approved (current: {Status}).");
            if (!allowSelfApproval && string.Equals(by, CreatedBy, StringComparison.OrdinalIgnoreCase))
                throw new AccountingDomainException("You created this voucher, so someone else must approve it (segregation of duties).");
            Status = VoucherStatus.Approved;
            ApprovedBy = by; ApprovedAt = DateTime.UtcNow;
            Touch(by);
        }

        public void Reject(string? by, string? reason)
        {
            if (Status != VoucherStatus.PendingApproval)
                throw new AccountingDomainException($"Only a pending voucher can be rejected (current: {Status}).");
            if (string.IsNullOrWhiteSpace(reason)) throw new AccountingDomainException("A reason is required to reject a voucher.");
            Status = VoucherStatus.Rejected;
            RejectionReason = reason.Trim();
            Touch(by);
        }

        /// <summary>Approved to posted. The number and period are decided by the posting engine.</summary>
        public void MarkPosted(string voucherNo, int fiscalPeriodId, string? by)
        {
            if (Status != VoucherStatus.Approved)
                throw new AccountingDomainException($"Only an approved voucher can be posted (current: {Status}).");
            EnsureBalanced();
            VoucherNo = voucherNo; FiscalPeriodId = fiscalPeriodId;
            Status = VoucherStatus.Posted;
            PostedBy = by; PostedAt = DateTime.UtcNow;
            Touch(by);
        }

        public void MarkReversed(int reversingVoucherId, string? by)
        {
            if (Status != VoucherStatus.Posted)
                throw new AccountingDomainException($"Only a posted voucher can be reversed (current: {Status}).");
            if (ReversedByVoucherId != null) throw new AccountingDomainException("This voucher has already been reversed.");
            Status = VoucherStatus.Reversed;
            ReversedByVoucherId = reversingVoucherId;
            Touch(by);
        }

        /// <summary>Builds the mirror voucher (debits and credits swapped), already approved and ready to post.</summary>
        public Voucher CreateReversal(DateTime date, string? reason, string? by)
        {
            if (Status != VoucherStatus.Posted)
                throw new AccountingDomainException($"Only a posted voucher can be reversed (current: {Status}).");
            if (ReversesVoucherId != null)
                throw new AccountingDomainException("A reversal voucher cannot itself be reversed; post a new voucher instead.");
            var mirror = Create(CompanyId, VoucherType, date, VoucherNo,
                string.IsNullOrWhiteSpace(reason) ? $"Reversal of {VoucherNo}" : $"Reversal of {VoucherNo}: {reason.Trim()}",
                CurrencyCode, ExchangeRate,
                Lines.OrderBy(l => l.LineNo).Select(l => new VoucherLineInput(l.AccountId, l.Credit, l.Debit, l.Narration, l.CostCenter, l.PartyId, l.DueDate,
                    l.TaxCodeId, l.TaxBase, l.TaxRate, l.IsTaxLine)),
                by);
            mirror.ReversesVoucherId = Id;
            mirror.Status = VoucherStatus.Approved;
            mirror.SubmittedBy = mirror.ApprovedBy = by;
            mirror.SubmittedAt = mirror.ApprovedAt = DateTime.UtcNow;
            return mirror;
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }

        /// <summary>Only drafts may be deleted (soft delete). Everything else is corrected by reversal.</summary>
        public void EnsureCanDelete()
        {
            if (!IsDeletable)
                throw new AccountingDomainException("Only draft vouchers can be deleted. Posted vouchers are corrected by reversal.");
        }

        /// <summary>Throws unless the voucher meets the double-entry rules. Called on save, submit and post.</summary>
        public void EnsureBalanced()
        {
            if (Lines.Count < 2)
                throw new AccountingDomainException("A voucher needs at least two lines.");
            foreach (var line in Lines) line.EnsureValid();
            if (Difference != 0)
                throw new AccountingDomainException(
                    $"The voucher is not balanced: debit {TotalDebit:N2}, credit {TotalCredit:N2}, difference {Difference:N2}.");
        }

        private void SetHeader(DateTime date, string? reference, string? narration, string currencyCode, decimal exchangeRate)
        {
            if (date == default) throw new AccountingDomainException("The voucher date is required.");
            if (string.IsNullOrWhiteSpace(currencyCode) || currencyCode.Trim().Length != 3)
                throw new AccountingDomainException("Currency code must be a 3-letter ISO code.");
            if (exchangeRate <= 0) throw new AccountingDomainException("The exchange rate must be greater than zero.");
            if (reference is { Length: > 100 }) throw new AccountingDomainException("Reference is limited to 100 characters.");
            if (narration is { Length: > 500 }) throw new AccountingDomainException("Narration is limited to 500 characters.");

            VoucherDate = date.Date;
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
            Narration = string.IsNullOrWhiteSpace(narration) ? null : narration.Trim();
            CurrencyCode = currencyCode.Trim().ToUpperInvariant();
            ExchangeRate = exchangeRate;
        }

        private void SetLines(IEnumerable<VoucherLineInput> inputs)
        {
            // Build and validate the new set first so a failure leaves the existing lines untouched.
            var fresh = new List<VoucherLine>();
            var no = 1;
            foreach (var input in inputs ?? Array.Empty<VoucherLineInput>())
                fresh.Add(VoucherLine.Create(no++, input));

            var debit = fresh.Sum(l => l.Debit);
            var credit = fresh.Sum(l => l.Credit);
            if (fresh.Count < 2) throw new AccountingDomainException("A voucher needs at least two lines.");
            if (fresh.Count(l => l.PartyId != null) > 1)
                throw new AccountingDomainException("A voucher can involve only one customer or supplier.");
            if (debit != credit)
                throw new AccountingDomainException(
                    $"The voucher is not balanced: debit {debit:N2}, credit {credit:N2}, difference {debit - credit:N2}.");

            Lines.Clear();
            foreach (var line in fresh) Lines.Add(line);
        }

        private void EnsureEditable()
        {
            if (!IsEditable)
                throw new AccountingDomainException(
                    $"A {Status} voucher cannot be edited. Posted vouchers are corrected by reversal.");
        }
    }

    public class VoucherLine : BaseEntity
    {
        public int VoucherId { get; private set; }
        public Voucher? Voucher { get; private set; }
        public int LineNo { get; private set; }
        public int AccountId { get; private set; }
        public Account? Account { get; private set; }
        public decimal Debit { get; private set; }
        public decimal Credit { get; private set; }
        public string? Narration { get; private set; }
        public string? CostCenter { get; private set; }
        /// <summary>Set on the receivable/payable line of a customer or supplier document.</summary>
        public int? PartyId { get; private set; }
        public DateTime? DueDate { get; private set; }
        /// <summary>On a counter line: the VAT code that produced a tax line. On a tax line: the code it posts for.</summary>
        public int? TaxCodeId { get; private set; }
        /// <summary>Tax lines only: the amount the tax was computed on and the rate used (kept so later rate changes do not rewrite history).</summary>
        public decimal? TaxBase { get; private set; }
        public decimal? TaxRate { get; private set; }
        public bool IsTaxLine { get; private set; }

        private VoucherLine() { }

        internal static VoucherLine Create(int lineNo, VoucherLineInput input)
        {
            ArgumentNullException.ThrowIfNull(input);
            var line = new VoucherLine
            {
                LineNo = lineNo, AccountId = input.AccountId, Debit = input.Debit, Credit = input.Credit,
                Narration = string.IsNullOrWhiteSpace(input.Narration) ? null : input.Narration.Trim(),
                CostCenter = string.IsNullOrWhiteSpace(input.CostCenter) ? null : input.CostCenter.Trim(),
                PartyId = input.PartyId, DueDate = input.DueDate?.Date,
                TaxCodeId = input.TaxCodeId, TaxBase = input.TaxBase, TaxRate = input.TaxRate, IsTaxLine = input.IsTaxLine
            };
            line.EnsureValid();
            return line;
        }

        /// <summary>Exactly one side, strictly positive, at most 4 decimals (no silent rounding).</summary>
        internal void EnsureValid()
        {
            var where = $"Line {LineNo}: ";
            if (AccountId <= 0) throw new AccountingDomainException(where + "choose an account.");
            if (Debit < 0 || Credit < 0) throw new AccountingDomainException(where + "amounts cannot be negative.");
            if (Debit > 0 && Credit > 0) throw new AccountingDomainException(where + "a line cannot have both a debit and a credit.");
            if (Debit == 0 && Credit == 0) throw new AccountingDomainException(where + "enter a debit or a credit amount.");
            if (decimal.Round(Debit, 4) != Debit || decimal.Round(Credit, 4) != Credit)
                throw new AccountingDomainException(where + "amounts support at most 4 decimal places.");
            if (Narration is { Length: > 300 }) throw new AccountingDomainException(where + "narration is limited to 300 characters.");
            if (CostCenter is { Length: > 50 }) throw new AccountingDomainException(where + "cost center is limited to 50 characters.");
        }
    }
}
