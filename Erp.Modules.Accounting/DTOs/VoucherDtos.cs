using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.DTOs
{
    public class VoucherLineDto
    {
        public int AccountId { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public string? Narration { get; set; }
        public string? CostCenter { get; set; }
        /// <summary>Receipt, payment and contra forms: the single amount of a counter line.</summary>
        public decimal Amount { get; set; }
        // read side only
        public int? PartyId { get; set; }
        /// <summary>VAT code of a counter line on a sales/purchase document (input), or the code of a tax line (read side).</summary>
        public int? TaxCodeId { get; set; }
        public bool IsTaxLine { get; set; }
        public decimal? TaxBase { get; set; }
        public decimal? TaxRate { get; set; }
        public int LineNo { get; set; }
        public string? AccountCode { get; set; }
        public string? AccountName { get; set; }
    }

    /// <summary>Input for creating (Id == 0) or updating a draft voucher.</summary>
    public class VoucherSaveDto
    {
        public int Id { get; set; }
        public VoucherType VoucherType { get; set; } = VoucherType.Journal;
        public DateTime VoucherDate { get; set; } = DateTime.Today;
        public string? Reference { get; set; }
        public string? Narration { get; set; }
        public string CurrencyCode { get; set; } = "BDT";
        public decimal ExchangeRate { get; set; } = 1m;
        /// <summary>Receipt, payment and contra only: the cash/bank account (for a contra, the account money leaves).</summary>
        public int CashAccountId { get; set; }
        /// <summary>Customer or supplier of a sales, purchase, note, receipt or payment voucher (0 = none).</summary>
        public int PartyId { get; set; }
        public DateTime? DueDate { get; set; }
        /// <summary>Optional withholding (AIT/TDS/VDS) deducted from the whole document.</summary>
        public int? WithholdingCodeId { get; set; }
        /// <summary>Receipt/payment with a party: the whole amount; what is not allocated stays as the party's advance.</summary>
        public decimal PartyAmount { get; set; }
        public List<AllocationDto> Allocations { get; set; } = new();
        public List<VoucherLineDto> Lines { get; set; } = new();
        /// <summary>
        /// Sales or purchase document from another module: the VAT it charged per code, used instead of calculating it here.
        /// Not set by the voucher screens.
        /// </summary>
        public List<ChargedTaxDto>? ChargedTaxes { get; set; }
        /// <summary>Set by another module's gateway: the voucher must stay equal to that module's document (see <c>Voucher.LockedToSource</c>).</summary>
        public bool LockToSource { get; set; }
    }

    public class ChargedTaxDto
    {
        public int TaxCodeId { get; set; }
        public decimal Base { get; set; }
        public decimal Amount { get; set; }
        public decimal RatePercent { get; set; }
    }

    public class VoucherDetailDto : VoucherSaveDto
    {
        public string? VoucherNo { get; set; }
        public VoucherStatus Status { get; set; }
        public bool IsEditable { get; set; }
        public bool IsDeletable { get; set; }
        /// <summary>The module that made the voucher; null when it was entered in Accounting.</summary>
        public string? SourceModule { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public decimal TotalDebit { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal Difference => TotalDebit - TotalCredit;
        public string? SubmittedBy { get; set; }
        public string? ApprovedBy { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? RejectionReason { get; set; }
        public int? ReversesVoucherId { get; set; }
        public int? ReversedByVoucherId { get; set; }
        public List<ApprovalRecordDto> History { get; set; } = new();
        public string? PartyName { get; set; }
        /// <summary>Present once a party document is posted.</summary>
        public ItemSummaryDto? Item { get; set; }
        public decimal AllocatedTotal => Allocations.Sum(a => a.Amount);
    }

    public class AllocationDto
    {
        public int OpenItemId { get; set; }
        public decimal Amount { get; set; }
        // read side only
        public string? DocumentNo { get; set; }
        public DateTime? DocumentDate { get; set; }
        public decimal Outstanding { get; set; }
        public int? VoucherId { get; set; }
        /// <summary>Set on an applied match that may be removed; null when it may not (a reversal's own match).</summary>
        public int? RemovableMatchId { get; set; }
    }

    /// <summary>How a posted customer/supplier document stands.</summary>
    public class ItemSummaryDto
    {
        public int OpenItemId { get; set; }
        public bool IsCharge { get; set; }
        public decimal OriginalAmount { get; set; }
        public decimal OutstandingAmount { get; set; }
        public DateTime DueDate { get; set; }
        public ItemStatus Status { get; set; }
        /// <summary>Documents matched against this one (credits for a charge, charges for a credit).</summary>
        public List<AllocationDto> Matches { get; set; } = new();
    }

    public class ApprovalRecordDto
    {
        public string Action { get; set; } = string.Empty;
        public string? ActedBy { get; set; }
        public DateTime ActedAt { get; set; }
        public string? Comment { get; set; }
    }

    /// <summary>What posting would do, without doing it.</summary>
    public class VoucherPreviewDto
    {
        public int VoucherId { get; set; }
        public string? NextVoucherNo { get; set; }
        public string? PeriodName { get; set; }
        public List<string> Errors { get; set; } = new();
        public bool CanPost => Errors.Count == 0;
        public List<VoucherLineDto> Entries { get; set; } = new();
        public decimal TotalDebit { get; set; }
        public decimal TotalCredit { get; set; }
    }

    public class VoucherListItemDto
    {
        public int Id { get; set; }
        public VoucherType VoucherType { get; set; }
        public string? VoucherNo { get; set; }
        public DateTime VoucherDate { get; set; }
        public string? Reference { get; set; }
        public string? Narration { get; set; }
        public VoucherStatus Status { get; set; }
        public string? CreatedBy { get; set; }
        public decimal TotalDebit { get; set; }
    }

    public class VoucherSearchDto
    {
        public VoucherType? VoucherType { get; set; }
        public VoucherStatus? Status { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string? Text { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
    }

    public class VoucherListDto
    {
        public List<VoucherListItemDto> Items { get; set; } = new();
        public int Total { get; set; }
        public VoucherSearchDto Criteria { get; set; } = new();
        public int TotalPages => Criteria.PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)Criteria.PageSize));
    }
}
