using Erp.Core;
using Erp.Modules.Accounting.Enums;

namespace Erp.Modules.Accounting.Entities
{
    /// <summary>Counter for gap-free voucher numbers, one row per company + voucher type + fiscal year.</summary>
    public class VoucherSequence : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public VoucherType VoucherType { get; private set; }
        public int FiscalYearId { get; private set; }
        public int LastNumber { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        private VoucherSequence() { }

        public static VoucherSequence Create(int? companyId, VoucherType type, int fiscalYearId) =>
            new() { CompanyId = companyId, VoucherType = type, FiscalYearId = fiscalYearId };

        /// <summary>Takes the next number. Must run inside the posting transaction so a rollback also releases the number.</summary>
        public int Next() => ++LastNumber;

        /// <summary>Moves the counter past numbers that are already used, so <see cref="Next"/> gives a free one. Never moves back.</summary>
        public void SkipTo(int lastUsed) => LastNumber = Math.Max(LastNumber, lastUsed);

        public static string Format(VoucherType type, string fiscalYearName, int number) =>
            $"{Prefix(type)}-{fiscalYearName}-{number:D5}";

        public static string Prefix(VoucherType type) => type switch
        {
            VoucherType.Journal => "JV", VoucherType.Sales => "SV", VoucherType.Purchase => "PV",
            VoucherType.Receipt => "RV", VoucherType.Payment => "PY", VoucherType.Contra => "CV", VoucherType.YearEndClosing => "YC", _ => "VO"
        };
    }

    /// <summary>One posted debit or credit. Written once at posting and never changed or deleted.</summary>
    public class LedgerEntry : BaseEntity
    {
        public int? CompanyId { get; private set; }
        public int VoucherId { get; private set; }
        public int VoucherLineId { get; private set; }
        public string VoucherNo { get; private set; } = string.Empty;
        public int AccountId { get; private set; }
        public Account? Account { get; private set; }
        public int FiscalPeriodId { get; private set; }
        public DateTime PostingDate { get; private set; }
        public decimal Debit { get; private set; }
        public decimal Credit { get; private set; }
        public string? Narration { get; private set; }
        /// <summary>Written by year-end closing. The income statement leaves these out so a closed year still shows its profit.</summary>
        public bool IsClosing { get; private set; }

        private LedgerEntry() { }

        public static LedgerEntry From(Voucher voucher, VoucherLine line, int fiscalPeriodId, string? postedBy) => new()
        {
            CompanyId = voucher.CompanyId, VoucherId = voucher.Id, VoucherLineId = line.Id,
            VoucherNo = voucher.VoucherNo ?? throw new AccountingDomainException("The voucher has no number."),
            AccountId = line.AccountId, FiscalPeriodId = fiscalPeriodId, PostingDate = voucher.VoucherDate,
            Debit = line.Debit, Credit = line.Credit, Narration = line.Narration ?? voucher.Narration, CreatedBy = postedBy,
            IsClosing = voucher.VoucherType == VoucherType.YearEndClosing
        };
    }

    /// <summary>Who did what to a voucher, in order. Append-only.</summary>
    public class ApprovalRecord : BaseEntity
    {
        public int VoucherId { get; private set; }
        public string Action { get; private set; } = string.Empty;
        public string? ActedBy { get; private set; }
        public DateTime ActedAt { get; private set; }
        public string? Comment { get; private set; }

        private ApprovalRecord() { }

        public static ApprovalRecord Create(int voucherId, string action, string? by, string? comment) =>
            new() { VoucherId = voucherId, Action = action, ActedBy = by, ActedAt = DateTime.UtcNow, Comment = comment, CreatedBy = by };
    }
}
