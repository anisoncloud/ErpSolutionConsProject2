using Erp.Core.Contracts.Inventory;
using Erp.Infrastructure.Data;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Services;
using Xunit;

namespace Erp.Modules.Construction.Tests
{
    public class ProjectReportServiceTests : ServiceTestBase
    {
        private static readonly DateTime Today = DateTime.Today;
        private static readonly DateTime ThisMonth = new(Today.Year, Today.Month, 1);
        private static readonly DateTime LastMonth = ThisMonth.AddMonths(-1);
        private readonly FakeMaterials _materials = new();
        private readonly int _p1, _p2, _store = 77;

        public ProjectReportServiceTests()
        {
            using var db = Db();
            var p1 = Project.Create("P1", "Mirpur", null, null, null, null, 1_000_000, null, "t");
            p1.LinkStore(_store, "t");
            var p2 = Project.Create("P2", "Uttara", null, null, null, null, 0, null, "t");
            db.AddRange(p1, p2);
            db.Add(new ConstructionSetting { ContractorCostAccount = "5-1-4", ContractorPayableAccount = "2-1-9", SalaryAccount = "5-1-5", StaffAdvanceAccount = "1-1-9" });
            db.SaveChanges();
            (_p1, _p2) = (p1.Id, p2.Id);

            MaterialPurchaseLine Buy(DateTime d, int? project, int store, string seller, bool supplier, int product, string code, bool stocked, decimal qty, decimal rate, decimal? trucks = null) =>
                new(d, "Direct purchase", qty > 50 ? 1 : 2, "DP-1", project, store, seller, supplier, product, code, code + " name", code == "CEM" ? "BAG" : "CFT", stocked, qty, rate, qty * rate, trucks, null, null);
            _materials.Purchases.AddRange(new[]
            {
                Buy(LastMonth, _p1, _store, "Shop", false, 1, "CEM", true, 100, 480),
                Buy(Today, null, _store, "Seven Traders", true, 1, "CEM", true, 50, 510),       // a receipt into the store: no project of its own
                Buy(Today, _p1, _store, "Seven Traders", true, 2, "SAND", true, 1200, 45, 3),
                Buy(Today, _p1, _store, "Shop", false, 3, "BULB", false, 10, 120),             // not stocked: a cost at once
                Buy(Today, _p2, 0, "Shop", false, 1, "CEM", true, 10, 500)
            });
            _materials.Issues.AddRange(new[]
            {
                new MaterialIssueLine(LastMonth, 1, "ISS-1", _p1, "Columns", "Project P1", 1, "CEM", "CEM name", "BAG", 40, 19_200),
                new MaterialIssueLine(Today, 2, "ISS-2", _p1, "Roof", "Project P1", 2, "SAND", "SAND name", "CFT", 600, 27_000)
            });
            _materials.InStore = 80_000;
        }

        private ProjectReportService Reports() => new(new UnitOfWork(Db()), _materials);

        private async Task PostedCostsAsync()
        {
            var uow = new UnitOfWork(Db());
            var head = ExpenseHead.Create("Tea and snacks", "5-1-6", null, "t");
            var labour = ExpenseHead.Create("Labour payment", "5-1-2", null, "t");
            await uow.ExpenseHeads.AddAsync(head);
            await uow.ExpenseHeads.AddAsync(labour);
            await uow.SaveChangesAsync();
            var expenses = new SiteExpenseService(new UnitOfWork(Db()), As("site"));
            async Task Expense(DateTime date, int h, decimal amount)
            {
                var id = await expenses.SaveAsync(new SiteExpenseEditDto { ProjectId = _p1, ExpenseDate = date, PaymentAccountCode = "CASH",
                    Lines = { new SiteExpenseLineEditDto { ExpenseHeadId = h, Amount = amount } } });
                await expenses.PostAsync(id);
            }
            await Expense(LastMonth, labour.Id, 6000);
            await Expense(Today, head.Id, 500);
            await expenses.SaveAsync(new SiteExpenseEditDto { ProjectId = _p1, ExpenseDate = Today, PaymentAccountCode = "CASH",
                Lines = { new SiteExpenseLineEditDto { ExpenseHeadId = head.Id, Amount = 999 } } });   // a draft does not count

            var contractors = new ContractorService(new UnitOfWork(Db()), As("site"));
            var c = await contractors.SaveContractorAsync(new ContractorDto { Name = "Karim" });
            var wo = await contractors.SaveWorkOrderAsync(new WorkOrderDto { ProjectId = _p1, ContractorId = c, Description = "Rod binding", AgreedAmount = 200000 });
            async Task Entry(ContractorTransactionKind kind, decimal amount)
            {
                var id = await contractors.SaveTransactionAsync(new ContractorTransactionDto { Kind = kind, WorkOrderId = wo, TransactionDate = Today, Amount = amount, PaymentAccountCode = "CASH" });
                await contractors.PostTransactionAsync(id);
            }
            await Entry(ContractorTransactionKind.Bill, 100000);
            await Entry(ContractorTransactionKind.Payment, 70000);

            var salary = new SalaryService(new UnitOfWork(Db()), As("site"));
            var sheet = await salary.SaveSheetAsync(new SalarySheetEditDto { ProjectId = _p1, Year = LastMonth.Year, Month = LastMonth.Month, PaymentDate = Today,
                PaymentAccountCode = "CASH", Lines = { new SalaryLineDto { Name = "Guard Jalil", Gross = 12000, OtherDeduction = 400 } } });
            await salary.PostSheetAsync(sheet);
        }

        [Fact]
        public async Task The_project_cost_adds_up_every_kind_of_cost()
        {
            await PostedCostsAsync();
            var cost = (await Reports().ProjectCostAsync(_p1))!;
            Assert.Equal(46_200m, cost.MaterialConsumed);
            Assert.Equal(1_200m, cost.NotStocked);
            Assert.Equal(6_500m, cost.SiteExpenses);
            Assert.Equal(new[] { ("Labour payment", 6000m), ("Tea and snacks", 500m) }, cost.ExpensesByHead.Select(h => (h.Name, h.Amount)));
            Assert.Equal(100_000m, cost.ContractorBills);
            Assert.Equal(11_600m, cost.Salaries);   // gross less other cuts
            Assert.Equal(165_500m, cost.Total);
            Assert.Equal(16.6m, cost.BudgetUsedPercent);   // 165,500 of 1,000,000 → 16.55 rounds up
            Assert.Equal(48_000m + 25_500m + 54_000m, cost.MaterialsBought);   // stocked only, receipt into the store included
            Assert.Equal(80_000m, cost.MaterialsInStore);
            Assert.Equal(30_000m, cost.OwedToContractors);

            var all = await Reports().ProjectCostsAsync();
            Assert.Equal(2, all.Count);
            var p2 = all.Single(c => c.ProjectId == _p2);
            Assert.Equal((0m, 5_000m, (decimal?)null), (p2.Total, p2.MaterialsBought, p2.BudgetUsedPercent));
        }

        [Fact]
        public async Task Spending_counts_materials_when_bought_and_adds_every_section()
        {
            await PostedCostsAsync();
            var report = (await Reports().SpendingAsync(_p1, null, null))!;
            var c = report.Cost;
            Assert.Equal(new[] { ("CEM", true), ("SAND", true), ("BULB", false) },
                report.Materials.OrderBy(m => !m.IsStocked).ThenBy(m => m.ProductCode).Select(m => (m.ProductCode, m.IsStocked)));
            Assert.Equal(c.MaterialsBought, report.Materials.Where(m => m.IsStocked).Sum(m => m.Amount));
            Assert.Equal(c.NotStocked, report.Materials.Where(m => !m.IsStocked).Sum(m => m.Amount));
            var bill = Assert.Single(report.ContractorBills);
            Assert.EndsWith("Karim", bill.Name);
            Assert.Equal(100_000m, bill.Amount);
            Assert.Equal((LastMonth.ToString("MMMM yyyy"), 11_600m), (Assert.Single(report.Salaries).Name, report.Salaries[0].Amount));
            // 127,500 bought + 1,200 not stocked + 6,500 expenses + 100,000 contractor + 11,600 salaries
            Assert.Equal(246_800m, c.TotalSpent);

            var thisMonth = (await Reports().SpendingAsync(_p1, ThisMonth, Today))!;
            Assert.Equal((500m, 100_000m, 0m), (thisMonth.Cost.SiteExpenses, thisMonth.Cost.ContractorBills, thisMonth.Cost.Salaries));
            Assert.Empty(thisMonth.Salaries);
            Assert.Equal(25_500m + 54_000m + 1_200m + 500m + 100_000m, thisMonth.Cost.TotalSpent);
            Assert.Null(await Reports().SpendingAsync(9999, null, null));
        }

        [Fact]
        public async Task Spending_lists_each_contractor_bill_and_payment_and_totals_them_per_work_order()
        {
            await PostedCostsAsync();
            var report = (await Reports().SpendingAsync(_p1, null, null))!;
            var work = Assert.Single(report.ContractorWork);
            Assert.EndsWith("Karim", work.Contractor);
            Assert.Equal(("Rod binding", 200_000m, 100_000m, 70_000m, 30_000m), (work.Work, work.Agreed, work.Billed, work.Paid, work.Owed));
            Assert.Equal(report.Cost.ContractorBills, report.ContractorEntries.Where(e => e.IsBill).Sum(e => e.Amount));
            var payment = Assert.Single(report.ContractorEntries, e => !e.IsBill);
            Assert.Equal((70_000m, work.WorkOrderNumber), (payment.Amount, payment.WorkOrderNumber));

            // Before the entries: nothing billed or paid in the period, but what is owed now still shows.
            var earlier = (await Reports().SpendingAsync(_p1, null, ThisMonth.AddDays(-1)))!;
            Assert.Empty(earlier.ContractorEntries);
            Assert.Equal((0m, 0m, 30_000m), (earlier.ContractorWork[0].Billed, earlier.ContractorWork[0].Paid, earlier.ContractorWork[0].Owed));
        }

        [Fact]
        public async Task Spending_counts_an_order_in_full_when_ordered_whatever_is_received_or_paid()
        {
            var before = (await Reports().SpendingAsync(_p1, null, null))!.Cost;
            _materials.Orders.Add(new MaterialPurchaseLine(LastMonth, "Purchase order", 1, "PO-1", _p1, 0, "Seven Traders", true, 1, "CEM", "CEM name", "BAG", true,
                1000, 500, 500_000, null, null, null, 50));
            _materials.PaidOrders.Add(new OrderPaidAheadRow(1, "PO-1", _p1, "Seven Traders", LastMonth, "PartiallyReceived", 500_000, 300_000, 25_000, 0, Array.Empty<OrderPaymentLine>()));

            var report = (await Reports().SpendingAsync(_p1, null, null))!;
            var c = report.Cost;
            Assert.Equal(before.TotalSpent + 500_000m, c.TotalSpent);   // the payment is not added on top
            Assert.Equal((before.MaterialsBought, before.Total), (c.MaterialsBought, c.Total));   // cost and received figures as before
            Assert.Equal(275_000m, c.PaidAheadNow);
            var cement = report.Materials.Single(m => m.ProductCode == "CEM");
            Assert.Equal((1_150m, 573_500m), (cement.Quantity, cement.Amount));
            Assert.Equal(cement.Amount, report.Purchases.Where(l => l.ProductId == cement.ProductId).Sum(l => l.Amount));
        }

        [Fact]
        public async Task Spending_counts_staff_advances_once_and_lists_every_payment()
        {
            var salary = new SalaryService(new UnitOfWork(Db()), As("site"));
            async Task<int> Advance(int project, string name, DateTime date, decimal amount, bool post = true)
            {
                var id = await salary.SaveAdvanceAsync(new StaffAdvanceDto { ProjectId = project, Name = name, AdvanceDate = date, Amount = amount, PaymentAccountCode = "CASH" });
                if (post) await salary.PostAdvanceAsync(id);
                return id;
            }
            await Advance(_p1, "Guard Jalil", LastMonth, 3_000);
            await Advance(_p1, "Engineer Rafiq", Today, 5_000);
            await Advance(_p2, "Mason Kader", Today, 1_000);              // another project
            await Advance(_p1, "Guard Jalil", Today, 700, post: false);   // a draft does not count
            var sheet = await salary.SaveSheetAsync(new SalarySheetEditDto { ProjectId = _p1, Year = LastMonth.Year, Month = LastMonth.Month, PaymentDate = Today,
                PaymentAccountCode = "CASH", Lines =
                {
                    new SalaryLineDto { Name = "Guard Jalil", Designation = "Guard", Gross = 12_000, AdvanceDeduction = 2_000, OtherDeduction = 400 },
                    new SalaryLineDto { Name = "Engineer Rafiq", Designation = "Site engineer", Gross = 30_000 }
                } });
            await salary.PostSheetAsync(sheet);

            var report = (await Reports().SpendingAsync(_p1, null, null))!;
            var c = report.Cost;
            Assert.Equal(41_600m, c.Salaries);                   // cost: salary less other cuts
            Assert.Equal((39_600m, 8_000m, 47_600m), (c.SalariesPaid, c.AdvancesPaid, c.StaffPaid));
            Assert.Equal(c.MaterialsBought + c.NotStocked + 47_600m, c.TotalSpent);
            Assert.Equal(39_600m, Assert.Single(report.Salaries).Amount);
            Assert.Equal(4, report.StaffPayments.Count);
            Assert.Equal(47_600m, report.StaffPayments.Sum(p => p.Paid));
            var jalil = report.Staff.Single(s => s.Name == "Guard Jalil");
            Assert.Equal((12_000m, 3_000m, 2_000m, 400m, 9_600m, 12_600m, 1_000m, "Guard"),
                (jalil.Salary, jalil.AdvancesPaid, jalil.AdvanceCut, jalil.OtherCut, jalil.SalaryPaid, jalil.TotalPaid, jalil.AdvanceOwed, jalil.Designation));
            var rafiq = report.Staff.Single(s => s.Name == "Engineer Rafiq");
            Assert.Equal((35_000m, 5_000m), (rafiq.TotalPaid, rafiq.AdvanceOwed));
            Assert.Equal(2, report.Staff.Count);

            var thisMonth = (await Reports().SpendingAsync(_p1, ThisMonth, Today))!;
            Assert.Equal((0m, 5_000m), (thisMonth.Cost.SalariesPaid, thisMonth.Cost.AdvancesPaid));
            Assert.Equal("Engineer Rafiq", Assert.Single(thisMonth.StaffPayments).Name);

            var details = (await salary.GetSheetAsync(sheet))!;
            var j = details.Lines.Single(l => l.Name == "Guard Jalil");
            Assert.Equal((3_000m, 3_000m, 1_000m), (j.AdvanceTakenInMonth, j.AdvanceOwedBefore, j.AdvanceDueAfter));
            var r = details.Lines.Single(l => l.Name == "Engineer Rafiq");
            Assert.Equal((0m, 5_000m, 5_000m), (r.AdvanceTakenInMonth, r.AdvanceOwedBefore, r.AdvanceDueAfter));
        }

        [Fact]
        public async Task The_purchase_summary_gives_quantities_and_rates()
        {
            var report = await Reports().MaterialPurchasesAsync(_p1, null, null);
            var cement = report.Summary.Single(r => r.ProductCode == "CEM");
            Assert.Equal((150m, 73_500m, 490m, 480m, 510m), (cement.Quantity, cement.Amount, cement.AverageRate, cement.MinRate, cement.MaxRate));
            Assert.Equal((48_000m, 25_500m), (cement.FromShops, cement.FromSuppliers));
            var sand = report.Summary.Single(r => r.ProductCode == "SAND");
            Assert.Equal((1200m, 3m, 45m), (sand.Quantity, sand.Trucks, sand.AverageRate));
            Assert.Equal(4, report.Lines.Count);
            Assert.Single((await Reports().MaterialPurchasesAsync(_p1, null, null, "sand")).Summary);
            Assert.Equal(10m, Assert.Single((await Reports().MaterialPurchasesAsync(_p2, null, null)).Summary).Quantity);
        }

        [Fact]
        public async Task Consumption_shows_what_was_used_beside_what_was_bought()
        {
            var report = await Reports().MaterialConsumptionAsync(_p1, null, null);
            var cement = report.Summary.Single(r => r.ProductCode == "CEM");
            Assert.Equal((40m, 19_200m, 150m), (cement.Quantity, cement.Value, cement.Bought));
            Assert.Equal(2, report.Lines.Count);
            Assert.Empty((await Reports().MaterialConsumptionAsync(_p2, null, null)).Summary);
            Assert.Equal(77, _materials.LastBalanceStore ?? 77);
            Assert.Empty(await Reports().MaterialBalanceAsync(_p2, Today, Today));   // no site store
        }

        [Fact]
        public async Task Costs_by_month_split_each_kind_of_cost()
        {
            await PostedCostsAsync();
            var report = await Reports().CostsByMonthAsync(_p1, LastMonth, Today);
            var last = LastMonth.ToString("yyyy-MM");
            var now = ThisMonth.ToString("yyyy-MM");
            Assert.Equal(new[] { last, now }, report.Months);
            decimal Cell(string row, string month) => report.Rows.Single(r => r.Name == row).Months.GetValueOrDefault(month);
            Assert.Equal((19_200m, 27_000m), (Cell("Materials used", last), Cell("Materials used", now)));
            Assert.Equal(1_200m, Cell("Bought, not stocked", now));
            Assert.Equal((6_000m, 500m), (Cell("Site expenses", last), Cell("Site expenses", now)));
            Assert.Equal(500m, Cell("Tea and snacks", now));
            Assert.True(report.Rows.Single(r => r.Name == "Tea and snacks").Detail);
            Assert.Equal(100_000m, Cell("Contractor bills", now));
            Assert.Equal(11_600m, Cell("Salaries", last));
            Assert.Equal(19_200m + 6_000m + 11_600m, report.MonthTotal(last));   // heads are not counted twice
        }

        private class FakeMaterials : IProjectMaterialReport
        {
            public readonly List<MaterialPurchaseLine> Purchases = new();
            public readonly List<MaterialIssueLine> Issues = new();
            public decimal InStore { get; set; }
            public int? LastBalanceStore { get; private set; }

            private static bool In(DateTime d, ProjectMaterialFilter f) => (f.From == null || d >= f.From.Value.Date) && (f.To == null || d <= f.To.Value.Date);

            public Task<IReadOnlyList<MaterialPurchaseLine>> PurchaseLinesAsync(ProjectMaterialFilter f) => Task.FromResult<IReadOnlyList<MaterialPurchaseLine>>(
                Purchases.Where(l => In(l.Date, f) && ((l.ProjectId is int p && f.ProjectIds.Contains(p)) || f.WarehouseIds.Contains(l.WarehouseId))).ToList());

            public Task<IReadOnlyList<MaterialIssueLine>> IssueLinesAsync(ProjectMaterialFilter f) => Task.FromResult<IReadOnlyList<MaterialIssueLine>>(
                Issues.Where(l => In(l.Date, f) && l.ProjectId is int p && f.ProjectIds.Contains(p)).ToList());

            public Task<IReadOnlyList<MaterialBalanceRow>> BalanceAsync(int warehouseId, DateTime from, DateTime to)
            {
                LastBalanceStore = warehouseId;
                return Task.FromResult<IReadOnlyList<MaterialBalanceRow>>(new[] { new MaterialBalanceRow(1, "CEM", "Cement", "BAG", 0, 150, 40, 0, 110, InStore) });
            }

            public readonly List<MaterialPurchaseLine> Orders = new();
            public async Task<IReadOnlyList<MaterialPurchaseLine>> BoughtLinesAsync(ProjectMaterialFilter f) =>
                (await PurchaseLinesAsync(f)).Concat(Orders.Where(l => In(l.Date, f) && f.ProjectIds.Contains(l.ProjectId!.Value))).ToList();

            public readonly List<OrderPaidAheadRow> PaidOrders = new();
            public Task<IReadOnlyList<OrderPaidAheadRow>> OrdersPaidAheadAsync(ProjectMaterialFilter f) => Task.FromResult<IReadOnlyList<OrderPaidAheadRow>>(
                PaidOrders.Where(o => f.ProjectIds.Contains(o.ProjectId)).ToList());
        }
    }
}
