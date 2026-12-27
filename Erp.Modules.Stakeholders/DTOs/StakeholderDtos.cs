using Erp.Core.Contracts.Accounting;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Services;

namespace Erp.Modules.Stakeholders.DTOs
{
    public class StakeholderEditDto
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public string? NationalId { get; set; }
        public string? BankDetails { get; set; }
        public string? NomineeName { get; set; }
        public string? NomineeRelation { get; set; }
        public string? NomineePhone { get; set; }
        public string? Notes { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class StakeholderListItemDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Phone { get; set; }
        public bool IsActive { get; set; }
        public bool HasLogin { get; set; }
        /// <summary>The amount of the plan of the current month, or null when nothing is expected monthly.</summary>
        public decimal? Monthly { get; set; }
        /// <summary>Opening balance and deposits.</summary>
        public decimal Deposited { get; set; }
        public decimal Withdrawn { get; set; }
        public decimal Balance => Deposited - Withdrawn;
        public decimal TotalDue { get; set; }
        public decimal Overdue { get; set; }
    }

    public class PlanDto
    {
        public decimal MonthlyAmount { get; set; }
        public int DueDay { get; set; }
        public DateTime StartMonth { get; set; }
        public DateTime? EndMonth { get; set; }
        public bool IsCurrent { get; set; }
    }

    public class PlanInput
    {
        public decimal MonthlyAmount { get; set; }
        public int DueDay { get; set; } = 10;
        public DateTime? StartMonth { get; set; }
        public DateTime? EndMonth { get; set; }
    }

    public class StatementLineDto
    {
        public int EntryId { get; set; }
        public string Number { get; set; } = string.Empty;
        public DateTime Date { get; set; }
        public EntryType Type { get; set; }
        public string? Details { get; set; }
        public decimal In { get; set; }
        public decimal Out { get; set; }
        public decimal Balance { get; set; }
    }

    /// <summary>One stakeholder with their money: the office page and the stakeholder's own page are both built from it.</summary>
    public class StakeholderDetailsDto
    {
        public StakeholderEditDto Profile { get; set; } = new();
        public Guid? UserId { get; set; }
        public decimal Deposited { get; set; }
        public decimal Withdrawn { get; set; }
        public decimal Balance => Deposited - Withdrawn;
        public DueSchedule Dues { get; set; } = new();
        public List<PlanDto> Plans { get; set; } = new();
        public List<StatementLineDto> Statement { get; set; } = new();
        /// <summary>The stakeholder's own submissions that wait for the office or were refused lately; stakeholder pages only.</summary>
        public List<EntryListItemDto> Submissions { get; set; } = new();
        /// <summary>Not posted yet; office only.</summary>
        public List<EntryListItemDto> Drafts { get; set; } = new();
    }

    public class EntryListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public EntryType Type { get; set; }
        public DateTime Date { get; set; }
        public int StakeholderId { get; set; }
        public string StakeholderLabel { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public decimal Amount { get; set; }
        public EntryStatus Status { get; set; }
        public bool SubmittedByStakeholder { get; set; }
        /// <summary>Why it was cancelled; for a submission this is what the stakeholder is told.</summary>
        public string? CancelReason { get; set; }
    }

    /// <summary>An uploaded file as it arrives; the entity checks what it really is.</summary>
    public record SlipUpload(string? FileName, byte[] Content);

    public record SlipFile(string FileName, string ContentType, byte[] Content);

    public class EntryEditDto
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public EntryType Type { get; set; } = EntryType.Deposit;
        public int StakeholderId { get; set; }
        public DateTime EntryDate { get; set; } = DateTime.Today;
        public decimal Amount { get; set; }
        public string? AccountCode { get; set; }
        public PaymentMethod Method { get; set; } = PaymentMethod.Cash;
        public string? Reference { get; set; }
        public string? Notes { get; set; }
        public DepositUse Use { get; set; } = DepositUse.Extra;
        /// <summary>Chosen months, any day of each.</summary>
        public List<DateTime> Months { get; set; } = new();
        public bool SubmittedByStakeholder { get; set; }
        public bool HasSlip { get; set; }
    }

    public class EntryFormOptions
    {
        public string StakeholderLabel { get; set; } = string.Empty;
        public decimal Balance { get; set; }
        public bool HasPlan { get; set; }
        public decimal TotalDue { get; set; }
        /// <summary>Months with something left to pay, up to a year ahead.</summary>
        public List<MonthDue> OpenMonths { get; set; } = new();
        /// <summary>Cash and bank accounts; for an opening balance also the ordinary accounts.</summary>
        public List<PostingAccountDto> Accounts { get; set; } = new();
    }

    public class EntryDetailsDto : EntryEditDto
    {
        public EntryStatus Status { get; set; }
        public string StakeholderCode { get; set; } = string.Empty;
        public string StakeholderName { get; set; } = string.Empty;
        public string? StakeholderPhone { get; set; }
        public string? AccountName { get; set; }
        public string? CreatedBy { get; set; }
        public string? PostedBy { get; set; }
        public DateTime? PostedAt { get; set; }
        public string? CancelReason { get; set; }
        public string? ReversalReason { get; set; }
        /// <summary>The months a posted deposit paid.</summary>
        public List<MonthCover> Covers { get; set; } = new();
        public string? ReceiptHeading { get; set; }
        public bool AccountingConnected { get; set; }
        public int? VoucherId { get; set; }
        public string? VoucherNo { get; set; }
        public string? VoucherStatus { get; set; }
    }

    public class StakeholderSettingsDto
    {
        public string? DepositAccount { get; set; }
        public string? OpeningAccount { get; set; }
        public string? ReceiptHeading { get; set; }
        public IReadOnlyList<PostingAccountDto> Accounts { get; set; } = Array.Empty<PostingAccountDto>();
        public IReadOnlyList<PostingAccountDto> CashAccounts { get; set; } = Array.Empty<PostingAccountDto>();
    }
}
