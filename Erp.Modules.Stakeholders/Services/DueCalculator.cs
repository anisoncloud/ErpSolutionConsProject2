using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;

namespace Erp.Modules.Stakeholders.Services
{
    public class MonthDue
    {
        public DateTime Month { get; init; }
        public DateTime DueDate { get; init; }
        public decimal Amount { get; init; }
        public decimal Paid { get; set; }
        public decimal Remaining => Amount - Paid;
        public DueStatus Status { get; set; }
    }

    public record MonthCover(DateTime Month, decimal Amount);

    public class DueSchedule
    {
        /// <summary>Every planned month up to the current one, and later ones as far as they are paid or asked for.</summary>
        public List<MonthDue> Months { get; init; } = new();
        /// <summary>Which months each posted deposit paid, by entry id.</summary>
        public Dictionary<int, List<MonthCover>> Covers { get; init; } = new();
        /// <summary>Money paid for the plan with no planned month left to take it (e.g. the plan was stopped).</summary>
        public decimal Unused { get; set; }
        /// <summary>Unpaid up to and including the current month.</summary>
        public decimal TotalDue { get; set; }
        public decimal Overdue { get; set; }
        /// <summary>Paid for months after the current one.</summary>
        public decimal PaidAhead { get; set; }
    }

    /// <summary>
    /// Works out dues from the plans and the posted deposits; nothing about dues is stored, so a reversal or a plan change is right
    /// at once. Deposits are taken in the order they were posted, which keeps earlier receipts as they were printed. Dues are only a
    /// reminder and never reach Accounting.
    /// </summary>
    public static class DueCalculator
    {
        /// <summary>How far ahead of the current month a payment can reach.</summary>
        public const int MaxMonthsAhead = 120;

        public static DueSchedule Build(IEnumerable<DepositPlan> plans, IEnumerable<StakeholderEntry> entries, DateTime today, int showAhead = 0)
        {
            var planList = plans.OrderBy(p => p.StartMonth).ToList();
            var schedule = new DueSchedule();
            var current = StakeholderAccount.MonthOf(today);
            var months = new List<MonthDue>();
            if (planList.Count > 0)
                for (var m = planList[0].StartMonth; m <= current.AddMonths(MaxMonthsAhead); m = m.AddMonths(1))
                    if (planList.FirstOrDefault(p => p.Covers(m)) is { } plan)
                        months.Add(new MonthDue { Month = m, DueDate = m.AddDays(plan.DueDay - 1), Amount = plan.MonthlyAmount });

            var byMonth = months.ToDictionary(m => m.Month);
            var firstOpen = 0;
            foreach (var e in entries.Where(e => e.Status == EntryStatus.Posted && e.IsForDues).OrderBy(e => e.PostedAt).ThenBy(e => e.Id))
            {
                var left = e.Amount;
                var covers = new Dictionary<DateTime, decimal>();
                void Pay(MonthDue m)
                {
                    var pay = Math.Min(left, m.Remaining);
                    if (pay <= 0) return;
                    m.Paid += pay;
                    left -= pay;
                    covers[m.Month] = covers.GetValueOrDefault(m.Month) + pay;
                }
                foreach (var chosen in e.Months)
                    if (byMonth.TryGetValue(chosen, out var m)) Pay(m);
                for (var i = firstOpen; i < months.Count && left > 0; i++) Pay(months[i]);
                while (firstOpen < months.Count && months[firstOpen].Remaining <= 0) firstOpen++;
                schedule.Unused += left;
                schedule.Covers[e.Id] = covers.OrderBy(c => c.Key).Select(c => new MonthCover(c.Key, c.Value)).ToList();
            }

            foreach (var m in months)
                m.Status = m.Remaining <= 0 ? DueStatus.Paid
                    : m.Month > current ? DueStatus.Upcoming
                    : m.DueDate < today.Date ? DueStatus.Overdue : DueStatus.Due;
            var lastPaid = months.LastOrDefault(m => m.Paid > 0)?.Month ?? current;
            var last = current.AddMonths(showAhead) > lastPaid ? current.AddMonths(showAhead) : lastPaid;
            schedule.Months.AddRange(months.Where(m => m.Month <= last));
            schedule.TotalDue = months.Where(m => m.Month <= current).Sum(m => m.Remaining);
            schedule.Overdue = months.Where(m => m.Status == DueStatus.Overdue).Sum(m => m.Remaining);
            schedule.PaidAhead = months.Where(m => m.Month > current).Sum(m => m.Paid);
            return schedule;
        }
    }
}
