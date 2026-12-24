using Erp.Core.Contracts.Accounting;
using Erp.Infrastructure.Data;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Erp.Modules.Construction.Tests
{
    public class SiteExpenseServiceTests : ServiceTestBase
    {
        private static readonly DateTime Today = DateTime.Today;
        private readonly FakeAccounting _accounting = new();
        private int _p1, _closed, _labour, _tips, _tea, _water;

        public SiteExpenseServiceTests()
        {
            using var db = Db();
            var p1 = Project.Create("P1", "Mirpur", null, null, null, null, 0, null, "t");
            p1.SetStatus(ProjectStatus.Running, "t");
            var closed = Project.Create("P9", "Old house", null, null, null, null, 0, null, "t");
            closed.SetStatus(ProjectStatus.Completed, "t");
            db.AddRange(p1, closed);
            ExpenseHead H(string name, string code) { var h = ExpenseHead.Create(name, code, null, "t"); db.Add(h); return h; }
            var labour = H("Labour payment", "5-1-2");
            var tips = H("Labour tips", "5-1-3");
            var tea = H("Tea and snacks", "5-1-6");
            var water = H("Drinking water", "5-1-6");
            db.SaveChanges();
            (_p1, _closed, _labour, _tips, _tea, _water) = (p1.Id, closed.Id, labour.Id, tips.Id, tea.Id, water.Id);
        }

        private SiteExpenseService Expenses(TestUser? user = null, bool withAccounting = true) =>
            new(new UnitOfWork(Db()), user ?? As("site"), withAccounting ? _accounting : null);

        private SiteExpenseEditDto Expense(int? project = null, params (int Head, decimal Amount, string? PaidTo)[] lines)
        {
            var dto = new SiteExpenseEditDto { ExpenseDate = Today, ProjectId = project ?? _p1, PaymentAccountCode = "CASH" };
            foreach (var (head, amount, paidTo) in lines) dto.Lines.Add(new SiteExpenseLineEditDto { ExpenseHeadId = head, Amount = amount, PaidTo = paidTo });
            return dto;
        }

        private SiteExpenseEditDto DayOnSite() =>
            Expense(null, (_labour, 6000, "Sardar Karim"), (_tips, 300, null), (_tea, 250, "Tea stall"), (_water, 120, null));

        [Fact]
        public async Task Saving_numbers_the_expense_and_keeps_its_lines()
        {
            var id = await Expenses().SaveAsync(DayOnSite());
            var saved = (await Expenses().GetAsync(id))!;
            Assert.Equal($"EXP-{Today.Year}-0001", saved.Number);
            Assert.Equal(SiteExpenseStatus.Draft, saved.Status);
            Assert.Equal(6670m, saved.Total);
            Assert.Equal(new[] { "Labour payment", "Labour tips", "Tea and snacks", "Drinking water" }, saved.Lines.Select(l => l.HeadName));
            Assert.Equal("P1 - Mirpur", saved.ProjectLabel);
            Assert.Equal($"EXP-{Today.Year}-0002", (await Expenses().GetAsync(await Expenses().SaveAsync(DayOnSite())))!.Number);
        }

        [Fact]
        public async Task Posting_sends_one_journal_with_the_project_as_cost_center()
        {
            var id = await Expenses().SaveAsync(DayOnSite());
            await Expenses().PostAsync(id);

            var journal = Assert.Single(_accounting.Journals);
            Assert.Equal(("Construction", $"EXP:{id}"), (journal.SourceModule, journal.SourceKey));
            Assert.Equal(journal.Lines.Sum(l => l.Debit), journal.Lines.Sum(l => l.Credit));
            // Tea and water share an account: one debit line for both.
            var food = Assert.Single(journal.Lines, l => l.AccountCode == "5-1-6");
            Assert.Equal(370m, food.Debit);
            Assert.Contains("Tea stall", food.Narration);
            Assert.All(journal.Lines.Where(l => l.Debit > 0), l => Assert.Equal("P1", l.CostCenter));
            var cash = Assert.Single(journal.Lines, l => l.Credit > 0);
            Assert.Equal(("CASH", 6670m, (string?)null), (cash.AccountCode, cash.Credit, cash.CostCenter));

            var posted = (await Expenses().GetAsync(id))!;
            Assert.Equal(SiteExpenseStatus.Posted, posted.Status);
            Assert.Equal("Draft", posted.VoucherStatus);
            await Refused(() => Expenses().SaveAsync(new SiteExpenseEditDto { Id = id, ProjectId = _p1, ExpenseDate = Today, PaymentAccountCode = "CASH",
                Lines = { new SiteExpenseLineEditDto { ExpenseHeadId = _tea, Amount = 1 } } }), "draft");
        }

        [Fact]
        public async Task A_refusal_by_Accounting_is_reported()
        {
            _accounting.Refuse = "The period is closed.";
            var id = await Expenses().SaveAsync(DayOnSite());
            await Refused(() => Expenses().PostAsync(id), "The period is closed.");
            // (In SQL Server the refusal also undoes the posting; the in-memory test database has no transactions.)
            _accounting.Refuse = "You do not have permission to do this.";
            var other = await Expenses().SaveAsync(DayOnSite());
            await Refused(() => Expenses().PostAsync(other), "Accounting permission to create vouchers");
        }

        [Fact]
        public async Task Without_Accounting_the_expense_posts_and_can_be_sent_later()
        {
            var id = await Expenses().SaveAsync(DayOnSite());
            await Expenses(withAccounting: false).PostAsync(id);
            Assert.Empty(_accounting.Journals);
            await Expenses().SendToAccountingAsync(id);
            await Expenses().SendToAccountingAsync(id);   // the same key: Accounting keeps one voucher
            Assert.Single(_accounting.Journals);
        }

        [Fact]
        public async Task Bad_input_is_refused()
        {
            await Refused(() => Expenses().SaveAsync(Expense(0, (_tea, 10, null))), "project");
            await Refused(() => Expenses().SaveAsync(Expense(_closed, (_tea, 10, null))), "closed");
            await Refused(() => Expenses().SaveAsync(Expense(null)), "at least one");
            await Refused(() => Expenses().SaveAsync(Expense(null, (_tea, 0, null))), "greater than zero");
            await Refused(() => Expenses().SaveAsync(Expense(null, (0, 50, null))), "kind of expense");
            var future = Expense(null, (_tea, 10, null));
            future.ExpenseDate = Today.AddDays(1);
            await Refused(() => Expenses().SaveAsync(future), "future");
            var noCash = Expense(null, (_tea, 10, null));
            noCash.PaymentAccountCode = "5-1-6";
            await Refused(() => Expenses().SaveAsync(noCash), "cash or bank");
        }

        [Fact]
        public async Task Permissions_are_checked()
        {
            await Refused(() => Expenses(As("guard", ConstructionPermissions.ExpenseManage)).SaveAsync(DayOnSite()), "permission");
            var id = await Expenses().SaveAsync(DayOnSite());
            await Refused(() => Expenses(As("clerk", ConstructionPermissions.ExpensePost)).PostAsync(id), "permission");
            await Refused(() => Expenses(As("clerk", ConstructionPermissions.SetupManage)).SaveHeadAsync(new ExpenseHeadDto { Name = "X", AccountCode = "5-1-9" }), "permission");
        }

        [Fact]
        public async Task Reversal_waits_until_Accounting_lets_go_of_the_voucher()
        {
            var id = await Expenses().SaveAsync(DayOnSite());
            await Expenses().PostAsync(id);
            _accounting.SetStatus($"EXP:{id}", "Posted");
            await Refused(() => Expenses().ReverseAsync(id, "Entered twice"), "Reverse that voucher in Accounting first");
            _accounting.SetStatus($"EXP:{id}", "Reversed");
            await Expenses().ReverseAsync(id, "Entered twice");
            Assert.Equal(SiteExpenseStatus.Reversed, (await Expenses().GetAsync(id))!.Status);
        }

        [Fact]
        public async Task A_reversed_expense_is_copied_corrected_and_posted_as_a_new_one()
        {
            var id = await Expenses().SaveAsync(DayOnSite());
            await Expenses().PostAsync(id);
            _accounting.SetStatus($"EXP:{id}", "Reversed");
            await Expenses().ReverseAsync(id, "Wrong tips");
            Assert.Null(await Expenses().GetForEditAsync(id));

            var copy = (await Expenses().GetCopyAsync(id))!;
            Assert.Equal((0, (string?)null, _p1, "CASH", Today), (copy.Id, copy.Number, copy.ProjectId, copy.PaymentAccountCode, copy.ExpenseDate));
            Assert.Equal(new[] { (_labour, 6000m, "Sardar Karim"), (_tips, 300m, null), (_tea, 250m, "Tea stall"), (_water, 120m, null) },
                copy.Lines.Select(l => (l.ExpenseHeadId, l.Amount, l.PaidTo)));
            copy.Lines[1].Amount = 500;
            var fixedId = await Expenses().SaveAsync(copy);
            await Expenses().PostAsync(fixedId);

            var saved = (await Expenses().GetAsync(fixedId))!;
            Assert.Equal(($"EXP-{Today.Year}-0002", 6870m, SiteExpenseStatus.Posted), (saved.Number, saved.Total, saved.Status));
            var old = (await Expenses().GetAsync(id))!;
            Assert.Equal((6670m, SiteExpenseStatus.Reversed), (old.Total, old.Status));   // the old one is untouched
            Assert.Null(await Expenses().GetCopyAsync(9999));
        }

        [Fact]
        public async Task A_draft_can_be_cancelled_and_lists_filter()
        {
            var a = await Expenses().SaveAsync(DayOnSite());
            var b = await Expenses().SaveAsync(Expense(null, (_tea, 80, "Tea stall")));
            await Refused(() => Expenses().CancelAsync(a, ""), "reason");
            await Expenses().CancelAsync(a, "Wrong day");
            await Expenses().PostAsync(b);

            Assert.Equal(2, (await Expenses().ListAsync(_p1)).Count);
            var posted = Assert.Single(await Expenses().ListAsync(status: SiteExpenseStatus.Posted));
            Assert.Equal(("Tea and snacks", 80m), (posted.Heads, posted.Total));
            Assert.Single(await Expenses().ListAsync(term: "Sardar"));
            Assert.Empty(await Expenses().ListAsync(_closed));
            Assert.Empty(await Expenses().ListAsync(from: Today.AddDays(1)));
        }

        [Fact]
        public async Task Heads_need_a_posting_account_and_a_unique_name()
        {
            var id = await Expenses().SaveHeadAsync(new ExpenseHeadDto { Name = "Guard food", AccountCode = "5-1-6", IsActive = true });
            Assert.Equal("Site food", (await Expenses().GetHeadAsync(id))!.AccountName);
            await Refused(() => Expenses().SaveHeadAsync(new ExpenseHeadDto { Name = "Guard food", AccountCode = "5-1-6" }), "already");
            await Refused(() => Expenses().SaveHeadAsync(new ExpenseHeadDto { Name = "Petty", AccountCode = "CASH" }), "cannot take postings");

            // A head no longer in use stays on the drafts that have it, but new expenses cannot pick it.
            var draft = await Expenses().SaveAsync(Expense(null, (_water, 50, null)));
            await Expenses().SaveHeadAsync(new ExpenseHeadDto { Id = _water, Name = "Drinking water", AccountCode = "5-1-6", IsActive = false });
            await Expenses().SaveAsync(new SiteExpenseEditDto { Id = draft, ProjectId = _p1, ExpenseDate = Today, PaymentAccountCode = "CASH",
                Lines = { new SiteExpenseLineEditDto { ExpenseHeadId = _water, Amount = 60 } } });
            await Refused(() => Expenses().SaveAsync(Expense(null, (_water, 50, null))), "not in use");
            Assert.DoesNotContain(await Expenses().ListHeadsAsync(), h => h.Id == _water);
        }
    }
}
