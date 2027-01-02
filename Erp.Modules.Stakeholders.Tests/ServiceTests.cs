using Erp.Core.Contracts.Accounting;
using Erp.Infrastructure.Data;
using Erp.Infrastructure.Seed;
using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Security;
using Erp.Modules.Stakeholders.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using A = Erp.Modules.Accounting;

namespace Erp.Modules.Stakeholders.Tests
{
    /// <summary>
    /// The real services, seeder and Accounting on EF's in-memory database, one database per test. That provider has no transactions,
    /// row versions or unique indexes, so rollback and two people saving at once are not covered here.
    /// </summary>
    public class ServiceTests
    {
        private static readonly DateTime Today = DateTime.Today;
        private static readonly DateTime ThisMonth = new(Today.Year, Today.Month, 1);
        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        private readonly string _cash, _capital, _deposits;

        public ServiceTests()
        {
            using var db = Db();
            var roots = Enum.GetValues<A.Enums.AccountType>().ToDictionary(t => t, t => A.Entities.Account.CreateRoot(null, $"{(int)t}000", t.ToString(), t));
            db.AddRange(roots.Values);
            db.AddRange(A.Services.ChartTemplates.Build(roots));
            db.SaveChanges();
            Seed().GetAwaiter().GetResult();
            string Code(string name) => db.Set<A.Entities.Account>().Single(a => a.Name == name && !a.IsGroup).Code;
            (_cash, _capital, _deposits) = (Code("Cash in Hand"), Code("Reserves"), Code(StakeholdersSeeder.DepositAccount));
        }

        private AppDbContext Db() => new(_options);
        private async Task Seed()
        {
            await using var services = new ServiceCollection().AddScoped(_ => Db()).BuildServiceProvider();
            using var scope = services.CreateScope();
            await StakeholdersSeeder.SeedAsync(scope.ServiceProvider);
        }

        private IPurchaseAccountingGateway Gateway(UnitOfWork uow, TestUser user)
        {
            var audit = new A.Services.AuditService(uow, user);
            return new A.Services.PurchaseAccountingGateway(uow, user, new A.Services.AccountingIntegrationService(uow, user, audit),
                new A.Services.VoucherService(uow, user, audit, new A.Services.BangladeshTaxPolicy(), new NoEvents()));
        }

        private StakeholderService People(TestUser? user = null) => new(new UnitOfWork(Db()), user ?? new TestUser());
        private StakeholderEntryService Entries(TestUser? user = null)
        {
            var uow = new UnitOfWork(Db());
            return new StakeholderEntryService(uow, user ?? new TestUser(), Gateway(uow, user ?? new TestUser()));
        }
        private StakeholderPortalService Portal(Guid userId) => new(new UnitOfWork(Db()), new TestUser { UserId = userId });

        private Task<int> Add(string name = "Rahim") => People().SaveAsync(new StakeholderEditDto { Name = name, Notes = "office only" });

        private EntryEditDto Entry(int who, EntryType type, decimal amount, DateTime? date = null, DepositUse use = DepositUse.Extra, params DateTime[] months) => new()
        {
            StakeholderId = who, Type = type, Amount = amount, EntryDate = date ?? Today, AccountCode = type == EntryType.Opening ? _capital : _cash, Use = use, Months = months.ToList()
        };

        private async Task<int> Post(int who, EntryType type, decimal amount, DateTime? date = null, DepositUse use = DepositUse.Extra, params DateTime[] months)
        {
            var id = await Entries().SaveAsync(Entry(who, type, amount, date, use, months));
            await Entries().PostAsync(id);
            return id;
        }

        private static async Task Refused(Func<Task> action, string contains) =>
            Assert.Contains(contains, (await Assert.ThrowsAsync<StakeholderDomainException>(action)).Message);

        private void SetVoucher(int entryId, A.Enums.VoucherStatus status)
        {
            using var db = Db();
            var v = db.Set<A.Entities.Voucher>().Single(x => x.SourceModule == "Stakeholders" && x.SourceKey == $"STK:{entryId}");
            db.Entry(v).Property(x => x.Status).CurrentValue = status;
            db.SaveChanges();
        }

        [Fact]
        public async Task Balance_and_statement_follow_opening_deposits_and_withdrawals()
        {
            var id = await Add();
            await Post(id, EntryType.Opening, 100_000, Today.AddDays(-30));
            await Post(id, EntryType.Deposit, 50_000, Today.AddDays(-10));
            await Post(id, EntryType.Withdrawal, 30_000, Today.AddDays(-5));
            await Entries().SaveAsync(Entry(id, EntryType.Deposit, 999));   // a draft does not count
            var s = (await People().GetAsync(id))!;
            Assert.Equal((150_000m, 30_000m, 120_000m), (s.Deposited, s.Withdrawn, s.Balance));
            Assert.Equal(new[] { 100_000m, 150_000m, 120_000m }, s.Statement.Select(l => l.Balance));
            Assert.Single(s.Drafts);
            Assert.Equal("STK-00001", s.Profile.Code);
            var row = Assert.Single(await People().ListAsync());
            Assert.Equal(120_000, row.Balance);
        }

        [Fact]
        public async Task Each_kind_sends_a_balanced_draft_journal_to_the_right_accounts()
        {
            var id = await Add();
            var opening = await Post(id, EntryType.Opening, 100, Today);
            var deposit = await Post(id, EntryType.Deposit, 200);
            var withdrawal = await Post(id, EntryType.Withdrawal, 50);
            using var db = Db();
            var codes = db.Set<A.Entities.Account>().ToDictionary(a => a.Id, a => a.Code);
            (string Debit, string Credit, decimal Amount) Journal(int entry)
            {
                var v = db.Set<A.Entities.Voucher>().Include(x => x.Lines).Single(x => x.SourceKey == $"STK:{entry}");
                Assert.Equal(A.Enums.VoucherStatus.Draft, v.Status);
                var d = v.Lines.Single(l => l.Debit > 0);
                var c = v.Lines.Single(l => l.Credit > 0);
                Assert.Equal(d.Debit, c.Credit);
                return (codes[d.AccountId], codes[c.AccountId], d.Debit);
            }
            Assert.Equal((_capital, _deposits, 100m), Journal(opening));
            Assert.Equal((_cash, _deposits, 200m), Journal(deposit));
            Assert.Equal((_deposits, _cash, 50m), Journal(withdrawal));
        }

        [Fact]
        public async Task More_than_the_balance_cannot_be_withdrawn_not_even_on_an_earlier_day()
        {
            var id = await Add();
            await Post(id, EntryType.Deposit, 1000, Today.AddDays(-2));
            var tooMuch = await Entries().SaveAsync(Entry(id, EntryType.Withdrawal, 1001));
            await Refused(() => Entries().PostAsync(tooMuch), "not enough money");
            var tooEarly = await Entries().SaveAsync(Entry(id, EntryType.Withdrawal, 500, Today.AddDays(-3)));
            await Refused(() => Entries().PostAsync(tooEarly), "not enough money");
            await Post(id, EntryType.Withdrawal, 1000);
            Assert.Equal(0, (await People().GetAsync(id))!.Balance);
        }

        [Fact]
        public async Task There_is_one_opening_balance_and_nothing_is_dated_before_it()
        {
            var id = await Add();
            await Post(id, EntryType.Opening, 100, Today.AddDays(-5));
            await Refused(() => Entries().SaveAsync(Entry(id, EntryType.Opening, 5)), "already has an opening balance");
            var early = await Entries().SaveAsync(Entry(id, EntryType.Deposit, 5, Today.AddDays(-6)));
            await Refused(() => Entries().PostAsync(early), "stands for everything before it");
        }

        [Fact]
        public async Task Reversing_waits_for_accounting_and_never_leaves_withdrawn_money_uncovered()
        {
            var id = await Add();
            await People().SetPlanAsync(id, new PlanInput { MonthlyAmount = 500, StartMonth = ThisMonth });
            var deposit = await Post(id, EntryType.Deposit, 500, use: DepositUse.OldestDues);
            Assert.Equal(0, (await People().GetAsync(id))!.Dues.TotalDue);
            await Refused(() => Entries().ReverseAsync(deposit, "wrong person"), "Delete it in Accounting first");
            SetVoucher(deposit, A.Enums.VoucherStatus.Posted);
            await Refused(() => Entries().ReverseAsync(deposit, "wrong person"), "Reverse that voucher");
            SetVoucher(deposit, A.Enums.VoucherStatus.Reversed);
            var withdrawal = await Post(id, EntryType.Withdrawal, 200);
            await Refused(() => Entries().ReverseAsync(deposit, "wrong person"), "some of its money was withdrawn");
            SetVoucher(withdrawal, A.Enums.VoucherStatus.Reversed);
            await Entries().ReverseAsync(withdrawal, "not collected");
            await Entries().ReverseAsync(deposit, "wrong person");
            var s = (await People().GetAsync(id))!;
            Assert.Equal((0m, 500m), (s.Balance, s.Dues.TotalDue));   // the month is due again
        }

        [Fact]
        public async Task Several_past_months_are_paid_at_once_and_the_receipt_names_them()
        {
            var id = await Add();
            await People().SetPlanAsync(id, new PlanInput { MonthlyAmount = 5000, StartMonth = ThisMonth.AddMonths(-3) });
            Assert.Equal(20_000, (await People().GetAsync(id))!.Dues.TotalDue);
            Assert.Equal((DepositUse.OldestDues, 20_000m), ((await Entries().NewAsync(id, EntryType.Deposit)).Use, (await Entries().NewAsync(id, EntryType.Deposit)).Amount));
            var paid = await Post(id, EntryType.Deposit, 10_000, use: DepositUse.ChosenMonths, months: new[] { ThisMonth.AddMonths(-2), ThisMonth.AddMonths(-1) });
            Assert.Equal(new[] { ThisMonth.AddMonths(-2), ThisMonth.AddMonths(-1) }, (await Entries().GetAsync(paid))!.Covers.Select(c => c.Month));
            Assert.Equal(10_000, (await People().GetAsync(id))!.Dues.TotalDue);
            Assert.Single(await People().ListAsync(show: "due"));
            await Refused(() => Entries().SaveAsync(Entry(id, EntryType.Deposit, 5000, null, DepositUse.ChosenMonths, ThisMonth.AddMonths(-9))), "not in the monthly plan");
        }

        [Fact]
        public async Task A_plan_changes_from_this_month_on_once_monthly_money_came_in()
        {
            var id = await Add();
            await People().SetPlanAsync(id, new PlanInput { MonthlyAmount = 5000, StartMonth = ThisMonth.AddMonths(-3) });
            await People().SetPlanAsync(id, new PlanInput { MonthlyAmount = 4000, StartMonth = ThisMonth.AddMonths(-3) });   // a correction, nothing paid yet
            await Post(id, EntryType.Deposit, 4000, use: DepositUse.OldestDues);
            await Refused(() => People().SetPlanAsync(id, new PlanInput { MonthlyAmount = 1, StartMonth = ThisMonth.AddMonths(-1) }), "past months stay");
            await People().SetPlanAsync(id, new PlanInput { MonthlyAmount = 6000, StartMonth = ThisMonth });
            var s = (await People().GetAsync(id))!;
            Assert.Equal(new[] { 4000m, 6000m }, s.Plans.Select(p => p.MonthlyAmount));
            Assert.Equal(4000 * 2 + 6000, s.Dues.TotalDue);
            await People().StopPlanAsync(id, ThisMonth);
            Assert.Equal(8000, (await People().GetAsync(id))!.Dues.TotalDue);
        }

        [Fact]
        public async Task Without_a_plan_a_deposit_is_open_only_and_an_inactive_person_can_only_withdraw()
        {
            var id = await Add();
            await Refused(() => Entries().SaveAsync(Entry(id, EntryType.Deposit, 5, null, DepositUse.OldestDues)), "no monthly plan");
            await Post(id, EntryType.Deposit, 100);
            await People().SaveAsync(new StakeholderEditDto { Id = id, Name = "Rahim", IsActive = false });
            await Refused(() => Entries().SaveAsync(Entry(id, EntryType.Deposit, 5)), "inactive");
            await Post(id, EntryType.Withdrawal, 100);
        }

        [Fact]
        public async Task Withdrawals_need_their_own_permission_and_the_portal_permission_opens_nothing_else()
        {
            var id = await Add();
            await Post(id, EntryType.Deposit, 100);
            var clerk = new TestUser(StakeholderPermissions.WithdrawalApprove);
            var w = await Entries(clerk).SaveAsync(Entry(id, EntryType.Withdrawal, 10));
            await Refused(() => Entries(clerk).PostAsync(w), "permission");
            var outsider = new TestUser(StakeholderPermissions.All.Where(p => p != StakeholderPermissions.PortalOwn).ToArray());
            await Refused(() => People(outsider).ListAsync(), "permission");
            await Refused(() => People(outsider).GetAsync(id), "permission");
            await Refused(() => Entries(outsider).GetAsync(w), "permission");
            await Refused(() => Entries(outsider).ReverseAsync(w, "trying"), "permission");
        }

        [Fact]
        public async Task A_stakeholder_sees_their_own_posted_record_and_nobody_elses()
        {
            var (mine, other) = (await Add("Mina"), await Add("Karim"));
            var (minaLogin, karimLogin) = (Guid.NewGuid(), Guid.NewGuid());
            using (var db = Db())
            {
                db.Set<Stakeholder>().Single(s => s.Id == mine).LinkUser(minaLogin, "t");
                db.Set<Stakeholder>().Single(s => s.Id == other).LinkUser(karimLogin, "t");
                db.SaveChanges();
            }
            var myDeposit = await Post(mine, EntryType.Deposit, 100);
            var myDraft = await Entries().SaveAsync(Entry(mine, EntryType.Deposit, 5));
            var otherDeposit = await Post(other, EntryType.Deposit, 777);

            var page = (await Portal(minaLogin).GetMineAsync())!;
            Assert.Equal(("Mina", 100m), (page.Profile.Name, page.Balance));
            Assert.Null(page.Profile.Notes);
            Assert.Empty(page.Drafts);
            Assert.NotNull(await Portal(minaLogin).GetMyReceiptAsync(myDeposit));
            Assert.Null(await Portal(minaLogin).GetMyReceiptAsync(otherDeposit));
            Assert.Null(await Portal(minaLogin).GetMyReceiptAsync(myDraft));
            Assert.Null(await Portal(Guid.NewGuid()).GetMineAsync());
            Assert.Null(await Portal(Guid.Empty).GetMineAsync());

            await Portal(minaLogin).UpdateMyContactAsync("017", "Dhaka");
            Assert.Equal("017", (await People().GetAsync(mine))!.Profile.Phone);
            Assert.Null((await People().GetAsync(other))!.Profile.Phone);
        }

        // ------------------------------------------------------------ deposit slips

        private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 };
        private static SlipUpload Slip(byte[]? content = null) => new("C:\\my photos\\bank<slip>.html", content ?? Jpeg);
        private static EntryEditDto Submission(decimal amount = 500) => new()
        {
            Amount = amount, EntryDate = Today, Method = PaymentMethod.BankTransfer, Reference = "TT-9", AccountCode = "HACK", StakeholderId = 999, Notes = "x"
        };

        private async Task<(int Id, Guid Login)> WithLogin(string name)
        {
            var id = await Add(name);
            var login = Guid.NewGuid();
            using var db = Db();
            db.Set<Stakeholder>().Single(s => s.Id == id).LinkUser(login, "t");
            db.SaveChanges();
            return (id, login);
        }

        [Fact]
        public async Task A_submitted_deposit_counts_only_after_the_office_names_the_account_and_posts_it()
        {
            var (id, login) = await WithLogin("Mina");
            await Portal(login).SubmitDepositAsync(Submission(), Slip());
            var page = (await Portal(login).GetMineAsync())!;
            var sent = Assert.Single(page.Submissions);
            Assert.Equal((0m, 500m, EntryStatus.Draft), (page.Balance, sent.Amount, sent.Status));
            Assert.Equal(1, await Entries().CountWaitingAsync());
            Assert.Single(await Entries().ListAsync(waiting: true));

            var seen = (await Entries().GetAsync(sent.Id))!;
            Assert.Equal((id, "", null), (seen.StakeholderId, seen.AccountCode, seen.Notes));   // what the browser added is ignored
            Assert.True(seen.HasSlip && seen.SubmittedByStakeholder);
            await Refused(() => Entries().PostAsync(sent.Id), "choose the account");

            var edit = (await Entries().GetForEditAsync(sent.Id))!;
            edit.AccountCode = _cash;
            await Entries().SaveAsync(edit);   // no new file: the slip stays
            await Entries().PostAsync(sent.Id);
            page = (await Portal(login).GetMineAsync())!;
            Assert.Equal(500, page.Balance);
            Assert.Empty(page.Submissions);
            Assert.Equal(0, await Entries().CountWaitingAsync());
            Assert.True((await Portal(login).GetMyReceiptAsync(sent.Id))!.HasSlip);
        }

        [Fact]
        public async Task Sending_in_a_deposit_needs_its_own_permission()
        {
            var (id, login) = await WithLogin("Mina");
            var portal = new StakeholderPortalService(new UnitOfWork(Db()), new TestUser(StakeholderPermissions.PortalDeposit) { UserId = login });
            await Refused(() => portal.SubmitOptionsAsync(), "permission");
            await Refused(() => portal.SubmitDepositAsync(Submission(), Slip()), "permission");
            Assert.Empty(await Entries().ListAsync());
            await Post(id, EntryType.Deposit, 100);
            Assert.Equal(100, (await portal.GetMineAsync())!.Balance);   // still sees what the office entered
        }

        [Fact]
        public async Task The_slip_is_required_and_must_really_be_a_photo_or_a_pdf()
        {
            var (_, login) = await WithLogin("Mina");
            await Refused(() => Portal(login).SubmitDepositAsync(Submission(), null), "Attach the deposit slip");
            await Refused(() => Portal(login).SubmitDepositAsync(Submission(), Slip("<html><script>"u8.ToArray())), "JPG or PNG photo, or a PDF");
            var big = new byte[EntrySlip.MaxBytes + 1];
            Jpeg.CopyTo(big, 0);
            await Refused(() => Portal(login).SubmitDepositAsync(Submission(), Slip(big)), "up to 10 MB");
            Assert.Empty((await Portal(login).GetMineAsync())!.Submissions);
            await Portal(login).SubmitDepositAsync(Submission(), Slip());
            var file = (await Entries().GetSlipAsync((await Entries().ListAsync()).Single().Id))!;
            Assert.Equal(("bankslip.jpg", "image/jpeg"), (file.FileName, file.ContentType));
        }

        [Fact]
        public async Task A_slip_is_open_to_its_owner_and_the_office_only()
        {
            var (mina, minaLogin) = await WithLogin("Mina");
            var (_, karimLogin) = await WithLogin("Karim");
            await Portal(minaLogin).SubmitDepositAsync(Submission(), Slip());
            var id = (await Entries().ListAsync()).Single().Id;
            Assert.NotNull(await Portal(minaLogin).GetMySlipAsync(id));
            Assert.Null(await Portal(karimLogin).GetMySlipAsync(id));
            await Refused(() => Portal(karimLogin).WithdrawSubmissionAsync(id), "not found");
            await Refused(() => Entries(new TestUser(StakeholderPermissions.EntryView)).GetSlipAsync(id), "permission");
            // An office draft with a slip stays hidden until it is posted.
            var draft = await Entries().SaveAsync(Entry(mina, EntryType.Deposit, 5), Slip());
            Assert.Null(await Portal(minaLogin).GetMySlipAsync(draft));
            await Refused(() => Portal(minaLogin).WithdrawSubmissionAsync(draft), "not found");
        }

        [Fact]
        public async Task A_refused_deposit_shows_its_reason_and_one_can_be_taken_back_until_decided()
        {
            var (_, login) = await WithLogin("Mina");
            await Portal(login).SubmitDepositAsync(Submission(), Slip());
            var id = (await Entries().ListAsync()).Single().Id;
            await Entries().CancelAsync(id, "Not in our bank statement");
            Assert.Equal("Not in our bank statement", Assert.Single((await Portal(login).GetMineAsync())!.Submissions).CancelReason);
            await Refused(() => Portal(login).WithdrawSubmissionAsync(id), "already decided");
            for (var i = 0; i < StakeholderPortalService.MaxWaiting; i++) await Portal(login).SubmitDepositAsync(Submission(), Slip());
            await Refused(() => Portal(login).SubmitDepositAsync(Submission(), Slip()), "waiting for the office");
            await Portal(login).WithdrawSubmissionAsync((await Entries().ListAsync(waiting: true)).First().Id);
            // Four still waiting and the refused one; the one taken back is gone from the list.
            Assert.Equal(StakeholderPortalService.MaxWaiting, (await Portal(login).GetMineAsync())!.Submissions.Count);
            await Portal(login).SubmitDepositAsync(Submission(), Slip());
        }

        [Fact]
        public async Task The_seeder_adds_the_deposits_account_once()
        {
            await Seed();
            using var db = Db();
            Assert.Single(db.Set<A.Entities.Account>().Where(a => a.Name == StakeholdersSeeder.DepositAccount));
            Assert.Equal(_deposits, db.Set<StakeholderSetting>().Single().DepositAccount);
        }

        private class NoEvents : A.Services.IAccountingEventPublisher
        {
            public Task PublishAsync<TEvent>(TEvent accountingEvent) where TEvent : IAccountingEvent => Task.CompletedTask;
        }
    }

    /// <summary>Holds every permission of the module, and Accounting's, except those denied.</summary>
    public class TestUser : IStakeholderUserContext, A.Services.IAccountingUserContext
    {
        private readonly HashSet<string> _denied;
        public TestUser(params string[] denied) => _denied = denied.ToHashSet();
        public Guid? UserId { get; init; }
        public string? UserName => "office";
        public int? CompanyId => null;
        public string? IpAddress => null;
        public string CorrelationId => "tests";
        public bool HasPermission(string permission) => !_denied.Contains(permission);
    }
}
