using System.Globalization;
using Erp.Core;
using Erp.Modules.Stakeholders.Enums;

namespace Erp.Modules.Stakeholders.Entities
{
    public record EntryInput(DateTime Date, decimal Amount, string? AccountCode, PaymentMethod Method, string? Reference, string? Notes,
        DepositUse Use = DepositUse.Extra, IReadOnlyCollection<DateTime>? Months = null);

    /// <summary>
    /// Money in or out of a stakeholder's account. Draft, then posted (counts in the balance and sends a draft journal to
    /// Accounting), cancelled, or reversed (once Accounting no longer holds a live voucher for it). Never deleted.
    /// </summary>
    public class StakeholderEntry : BaseEntity
    {
        public const int MaxMonths = 60;
        private StakeholderEntry() { }

        public string Number { get; private set; } = string.Empty;
        public EntryType Type { get; private set; }
        public int StakeholderId { get; private set; }
        public int AccountId { get; private set; }
        public DateTime EntryDate { get; private set; }
        public decimal Amount { get; private set; }
        /// <summary>Sent in by the stakeholder from their own login; the office checks it, names the account and posts it.</summary>
        public bool SubmittedByStakeholder { get; private set; }
        /// <summary>The cash or bank account the money went to or came from. Empty on a stakeholder's submission until the office fills it in. For an opening balance, the other side of its journal.</summary>
        public string AccountCode { get; private set; } = string.Empty;
        public PaymentMethod Method { get; private set; }
        public string? Reference { get; private set; }
        public string? Notes { get; private set; }
        public DepositUse Use { get; private set; } = DepositUse.Extra;
        /// <summary>The chosen months as "2026-02,2026-03".</summary>
        public string? MonthList { get; private set; }
        public EntryStatus Status { get; private set; } = EntryStatus.Draft;
        public string? PostedBy { get; private set; }
        public DateTime? PostedAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? ReversalReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

        /// <summary>The effect on the balance.</summary>
        public decimal Signed => Type == EntryType.Withdrawal ? -Amount : Amount;
        public bool IsForDues => Type == EntryType.Deposit && Use != DepositUse.Extra;

        public IReadOnlyList<DateTime> Months => string.IsNullOrEmpty(MonthList)
            ? Array.Empty<DateTime>()
            : MonthList.Split(',').Select(m => DateTime.ParseExact(m, "yyyy-MM", CultureInfo.InvariantCulture)).ToList();

        public static StakeholderEntry Create(string number, EntryType type, int stakeholderId, int accountId, EntryInput input, DateTime today, string? by)
        {
            var e = new StakeholderEntry
            {
                Number = Text.Required(number, "The number", 30), Type = type, StakeholderId = stakeholderId, AccountId = accountId, CreatedBy = by
            };
            e.Update(input, today, by);
            return e;
        }

        /// <summary>A deposit the stakeholder says they made. It has no account yet and counts for nothing until the office posts it.</summary>
        public static StakeholderEntry Submit(string number, int stakeholderId, int accountId, EntryInput input, DateTime today, string? by)
        {
            var e = new StakeholderEntry
            {
                Number = Text.Required(number, "The number", 30), Type = EntryType.Deposit, StakeholderId = stakeholderId, AccountId = accountId,
                SubmittedByStakeholder = true, CreatedBy = by
            };
            e.Set(input, today, by);
            return e;
        }

        public void Update(EntryInput i, DateTime today, string? by)
        {
            Text.Required(i.AccountCode, Type == EntryType.Opening ? "The account for the other side" : "The cash or bank account", 50);
            Set(i, today, by);
        }

        private void Set(EntryInput i, DateTime today, string? by)
        {
            RequireDraft();
            if (i.Date.Date > today.Date) throw new StakeholderDomainException("The date cannot be in the future.");
            if (i.Date.Year < 1990) throw new StakeholderDomainException("Check the date.");
            var amount = Math.Round(i.Amount, 2, MidpointRounding.AwayFromZero);
            if (amount <= 0) throw new StakeholderDomainException("The amount must be greater than zero.");
            if (!Enum.IsDefined(i.Method) || !Enum.IsDefined(i.Use)) throw new StakeholderDomainException("Choose how it was paid and what it is for.");
            EntryDate = i.Date.Date;
            Amount = amount;
            AccountCode = Text.Optional(i.AccountCode, "The account", 50) ?? string.Empty;
            Method = i.Method;
            Reference = Text.Optional(i.Reference, "The reference", 100);
            Notes = Text.Optional(i.Notes, "The notes", 300);
            Use = Type == EntryType.Deposit ? i.Use : DepositUse.Extra;
            MonthList = null;
            if (Use == DepositUse.ChosenMonths)
            {
                var months = (i.Months ?? Array.Empty<DateTime>()).Select(StakeholderAccount.MonthOf).Distinct().OrderBy(m => m).ToList();
                if (months.Count == 0) throw new StakeholderDomainException("Choose at least one month.");
                if (months.Count > MaxMonths) throw new StakeholderDomainException($"One payment can name up to {MaxMonths} months.");
                MonthList = string.Join(",", months.Select(m => m.ToString("yyyy-MM", CultureInfo.InvariantCulture)));
            }
            Touch(by);
        }

        private void RequireDraft()
        {
            if (Status != EntryStatus.Draft) throw new StakeholderDomainException("Only a draft can be changed.");
        }

        public void MarkPosted(string? by, DateTime now)
        {
            RequireDraft();
            if (AccountCode.Length == 0) throw new StakeholderDomainException("First check the slip and choose the account that received the money (Check and post).");
            Status = EntryStatus.Posted;
            PostedBy = by;
            PostedAt = now;
            Touch(by);
        }

        public void Cancel(string? reason, string? by)
        {
            RequireDraft();
            CancelReason = Text.Reason(reason, "cancel");
            Status = EntryStatus.Cancelled;
            Touch(by);
        }

        public void MarkReversed(string? reason, string? by)
        {
            if (Status != EntryStatus.Posted) throw new StakeholderDomainException("Only a posted entry can be reversed.");
            ReversalReason = Text.Reason(reason, "reverse the entry");
            Status = EntryStatus.Reversed;
            Touch(by);
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }
}
