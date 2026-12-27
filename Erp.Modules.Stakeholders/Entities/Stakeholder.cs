using Erp.Core;
using Erp.Modules.Stakeholders.Enums;

namespace Erp.Modules.Stakeholders.Entities
{
    public record StakeholderProfile(string? Name, string? Phone, string? Email, string? Address, string? NationalId, string? BankDetails,
        string? NomineeName, string? NomineeRelation, string? NomineePhone, string? Notes);

    /// <summary>
    /// An outside person (or an employee) who puts money into the business. Not an employee record and not a login:
    /// <see cref="UserId"/> links an Identity user when they are given one.
    /// </summary>
    public class Stakeholder : BaseEntity
    {
        private readonly List<StakeholderAccount> _accounts = new();
        private Stakeholder() { }

        public string Code { get; private set; } = string.Empty;
        public string Name { get; private set; } = string.Empty;
        public string? Phone { get; private set; }
        public string? Email { get; private set; }
        public string? Address { get; private set; }
        public string? NationalId { get; private set; }
        /// <summary>Where withdrawals are paid: bank, branch and account number.</summary>
        public string? BankDetails { get; private set; }
        public string? NomineeName { get; private set; }
        public string? NomineeRelation { get; private set; }
        public string? NomineePhone { get; private set; }
        /// <summary>For the office only; never shown to the stakeholder.</summary>
        public string? Notes { get; private set; }
        /// <summary>The Identity user who sees this record on the stakeholder pages (soft link).</summary>
        public Guid? UserId { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<StakeholderAccount> Accounts => _accounts;

        public static Stakeholder Create(string code, StakeholderProfile profile, string? by)
        {
            var s = new Stakeholder { Code = Text.Required(code, "The code", 20), CreatedBy = by };
            s.Update(profile, true, by);
            s._accounts.Add(new StakeholderAccount { Kind = StakeholderAccountKind.Deposit, CreatedBy = by });
            return s;
        }

        public void Update(StakeholderProfile p, bool active, string? by)
        {
            Name = Text.Required(p.Name, "The name", 150);
            Phone = Text.Optional(p.Phone, "The phone", 30);
            Email = Text.Optional(p.Email, "The email", 100);
            Address = Text.Optional(p.Address, "The address", 300);
            NationalId = Text.Optional(p.NationalId, "The national ID", 30);
            BankDetails = Text.Optional(p.BankDetails, "The bank details", 300);
            NomineeName = Text.Optional(p.NomineeName, "The nominee's name", 150);
            NomineeRelation = Text.Optional(p.NomineeRelation, "The nominee's relation", 50);
            NomineePhone = Text.Optional(p.NomineePhone, "The nominee's phone", 30);
            Notes = Text.Optional(p.Notes, "The notes", 500);
            IsActive = active;
            Touch(by);
        }

        /// <summary>What stakeholders may change themselves. Bank details are not among them: a changed account could redirect a withdrawal.</summary>
        public void UpdateOwnContact(string? phone, string? address, string? by)
        {
            Phone = Text.Optional(phone, "The phone", 30);
            Address = Text.Optional(address, "The address", 300);
            Touch(by);
        }

        public void LinkUser(Guid userId, string? by)
        {
            if (UserId is not null) throw new StakeholderDomainException($"{Name} already has a login.");
            UserId = userId;
            Touch(by);
        }

        public void UnlinkUser(string? by) { UserId = null; Touch(by); }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    /// <summary>
    /// One kind of money a stakeholder holds with the business. The kind belongs to the account, not the person, so that a deposit
    /// can later be converted by a transfer between two accounts of the same person.
    /// </summary>
    public class StakeholderAccount : BaseEntity
    {
        private readonly List<DepositPlan> _plans = new();

        public int StakeholderId { get; set; }
        public Stakeholder? Stakeholder { get; set; }
        public StakeholderAccountKind Kind { get; set; }
        /// <summary>Renewed by every change of balance, so two changes at the same moment cannot both pass the balance check.</summary>
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        /// <summary>The monthly plans, one after another, never overlapping. None for a month: nothing is due (an open deposit).</summary>
        public IReadOnlyCollection<DepositPlan> Plans => _plans;

        public static DateTime MonthOf(DateTime d) => new(d.Year, d.Month, 1);

        /// <summary>
        /// Starts a plan from a month, ending the one before it. Once monthly money was received, months before the current one
        /// are settled history and only this month or later can change.
        /// </summary>
        public void SetPlan(decimal amount, int dueDay, DateTime startMonth, DateTime? endMonth, bool hasMonthlyDeposits, DateTime today, string? by)
        {
            amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            if (amount <= 0) throw new StakeholderDomainException("The monthly amount must be greater than zero.");
            if (dueDay is < 1 or > 28) throw new StakeholderDomainException("The due day must be between 1 and 28.");
            var start = MonthOf(startMonth);
            var end = endMonth is DateTime e ? MonthOf(e) : (DateTime?)null;
            if (end < start) throw new StakeholderDomainException("The last month cannot be before the first month.");
            if (start < MonthOf(today).AddYears(-20) || start > MonthOf(today).AddYears(5) || end > start.AddYears(50))
                throw new StakeholderDomainException("Check the first and last month.");
            CutFrom(start, hasMonthlyDeposits, today, by);
            _plans.Add(new DepositPlan { MonthlyAmount = amount, DueDay = dueDay, StartMonth = start, EndMonth = end, CreatedBy = by });
            Touch(by);
        }

        /// <summary>Nothing is due from this month on.</summary>
        public void StopPlan(DateTime fromMonth, bool hasMonthlyDeposits, DateTime today, string? by)
        {
            var from = MonthOf(fromMonth);
            if (!_plans.Any(p => p.EndMonth is null || p.EndMonth >= from)) throw new StakeholderDomainException("There is no monthly plan in or after that month.");
            CutFrom(from, hasMonthlyDeposits, today, by);
            Touch(by);
        }

        private void CutFrom(DateTime month, bool hasMonthlyDeposits, DateTime today, string? by)
        {
            // Filling a gap or a first plan is free; replacing months already in a plan is limited once money came in for them.
            var touchesPast = month < MonthOf(today) && _plans.Any(p => p.StartMonth < MonthOf(today) && (p.EndMonth is null || p.EndMonth >= month));
            if (hasMonthlyDeposits && touchesPast)
                throw new StakeholderDomainException("Monthly payments were already received, so past months stay as they are. Choose this month or later.");
            _plans.RemoveAll(p => p.StartMonth >= month);
            foreach (var p in _plans.Where(p => p.EndMonth is null || p.EndMonth >= month))
            {
                p.EndMonth = month.AddMonths(-1);
                p.UpdatedBy = by;
                p.UpdatedAt = DateTime.UtcNow;
            }
        }

        public void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    /// <summary>A fixed amount expected every month from <see cref="StartMonth"/> to <see cref="EndMonth"/> (both the first of the month).</summary>
    public class DepositPlan : BaseEntity
    {
        public int AccountId { get; set; }
        public decimal MonthlyAmount { get; set; }
        public int DueDay { get; set; }
        public DateTime StartMonth { get; set; }
        public DateTime? EndMonth { get; set; }
        public bool Covers(DateTime month) => month >= StartMonth && (EndMonth is null || month <= EndMonth);
    }

    /// <summary>Gap-free numbers per kind and year (DEP-2026-0001); codes run under year 0 (STK-00001).</summary>
    public class StakeholderSequence : BaseEntity
    {
        public string Key { get; set; } = string.Empty;
        public int Year { get; set; }
        public int LastNumber { get; set; }
    }

    /// <summary>One row: the Accounting accounts the journals use, and what a receipt shows at the top.</summary>
    public class StakeholderSetting : BaseEntity
    {
        public string? DepositAccount { get; set; }
        /// <summary>Suggested other side of an opening balance; can be changed on each one.</summary>
        public string? OpeningAccount { get; set; }
        public string? ReceiptHeading { get; set; }
    }
}
