using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Services;
using Xunit;

namespace Erp.Modules.Stakeholders.Tests
{
    public class DueCalculatorTests
    {
        private static readonly DateTime Today = new(2026, 4, 15);
        private int _id;

        private static DateTime M(int month, int year = 2026) => new(year, month, 1);
        private static DepositPlan Plan(decimal amount, DateTime start, DateTime? end = null, int day = 10) =>
            new() { MonthlyAmount = amount, DueDay = day, StartMonth = start, EndMonth = end };

        private StakeholderEntry Paid(decimal amount, DepositUse use = DepositUse.OldestDues, params DateTime[] months)
        {
            var e = StakeholderEntry.Create("DEP-1", EntryType.Deposit, 1, 1, new EntryInput(Today, amount, "CASH", PaymentMethod.Cash, null, null, use, months), Today, "t");
            e.Id = ++_id;
            e.MarkPosted("t", Today.AddMinutes(_id));
            return e;
        }

        private static decimal PaidIn(DueSchedule s, DateTime month) => s.Months.Single(m => m.Month == month).Paid;

        [Fact]
        public void The_oldest_month_is_paid_first_and_the_rest_stays_due()
        {
            var s = DueCalculator.Build(new[] { Plan(5000, M(1)) }, new[] { Paid(5000), Paid(2000) }, Today);
            Assert.Equal(new[] { DueStatus.Paid, DueStatus.Overdue, DueStatus.Overdue, DueStatus.Overdue }, s.Months.Select(m => m.Status));
            Assert.Equal(3000, s.Months[1].Remaining);
            Assert.Equal(13000, s.TotalDue);
            Assert.Equal(13000, s.Overdue);
        }

        [Fact]
        public void The_current_month_is_due_but_not_overdue_until_its_day_has_passed()
        {
            var s = DueCalculator.Build(new[] { Plan(5000, M(3), day: 15) }, Array.Empty<StakeholderEntry>(), Today);
            Assert.Equal(new[] { DueStatus.Overdue, DueStatus.Due }, s.Months.Select(m => m.Status));
            Assert.Equal((10000m, 5000m), (s.TotalDue, s.Overdue));
        }

        [Fact]
        public void One_payment_clears_several_months_and_reaches_ahead()
        {
            var first = Paid(7000);
            var many = Paid(23000);
            var s = DueCalculator.Build(new[] { Plan(5000, M(1)) }, new[] { first, many }, Today);
            Assert.Equal(0, s.TotalDue);
            Assert.Equal(10000, s.PaidAhead);
            Assert.Equal(new[] { new MonthCover(M(2), 3000), new(M(3), 5000), new(M(4), 5000), new(M(5), 5000), new(M(6), 5000) }, s.Covers[many.Id]);
        }

        [Fact]
        public void Chosen_months_come_first_and_what_is_left_goes_to_the_oldest()
        {
            var s = DueCalculator.Build(new[] { Plan(5000, M(1)) }, new[] { Paid(6000, DepositUse.ChosenMonths, M(3)) }, Today);
            Assert.Equal((1000m, 0m, 5000m, 0m), (PaidIn(s, M(1)), PaidIn(s, M(2)), PaidIn(s, M(3)), PaidIn(s, M(4))));
            Assert.Equal(14000, s.TotalDue);
        }

        [Fact]
        public void Extra_deposits_do_not_pay_dues_and_no_plan_means_nothing_is_due()
        {
            Assert.Equal(20000, DueCalculator.Build(new[] { Plan(5000, M(1)) }, new[] { Paid(9000, DepositUse.Extra) }, Today).TotalDue);
            var open = DueCalculator.Build(Array.Empty<DepositPlan>(), new[] { Paid(9000, DepositUse.Extra) }, Today);
            Assert.Empty(open.Months);
            Assert.Equal(0, open.TotalDue);
        }

        [Fact]
        public void A_paused_month_and_a_new_amount_are_respected()
        {
            var s = DueCalculator.Build(new[] { Plan(5000, M(1), M(1)), Plan(8000, M(3)) }, new[] { Paid(6000) }, Today);
            Assert.Equal(new[] { M(1), M(3), M(4) }, s.Months.Select(m => m.Month));
            Assert.Equal((5000m, 1000m), (PaidIn(s, M(1)), PaidIn(s, M(3))));
            Assert.Equal(15000, s.TotalDue);
        }

        [Fact]
        public void Money_beyond_the_plan_is_kept_as_unused()
        {
            var s = DueCalculator.Build(new[] { Plan(5000, M(1), M(2)) }, new[] { Paid(12000) }, Today);
            Assert.Equal((0m, 2000m), (s.TotalDue, s.Unused));
        }

        [Fact]
        public void A_later_payment_never_changes_what_an_earlier_receipt_covered()
        {
            var first = Paid(5000, DepositUse.ChosenMonths, M(3));
            var before = DueCalculator.Build(new[] { Plan(5000, M(1)) }, new[] { first }, Today).Covers[first.Id];
            var after = DueCalculator.Build(new[] { Plan(5000, M(1)) }, new[] { Paid(15000), first }, Today).Covers[first.Id];
            Assert.Equal(before, after);
        }
    }
}
