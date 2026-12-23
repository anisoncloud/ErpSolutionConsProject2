using Erp.Core.Contracts.Construction;
using Erp.Core.Contracts.Inventory;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Services;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>What Construction's reports read from Purchase &amp; Inventory.</summary>
    public class ProjectMaterialReportTests : ServiceTestBase
    {
        private readonly FakeProjects _projects = new();
        private readonly int _store;

        public ProjectMaterialReportTests()
        {
            using var db = Db();
            var w = new Warehouse { Code = "SITE-P1", Name = "Site store - P1", AllowNegativeSales = false };
            db.Add(w);
            db.SaveChanges();
            _store = w.Id;
            _projects.Add(new ProjectLookupDto(5, "P1", "Mirpur", _store, "Running", true));
            _projects.Add(new ProjectLookupDto(6, "P2", "Uttara", null, "Running", true));
        }

        private ProjectMaterialReport Report() => new(Uow());
        private ProjectMaterialFilter P1(DateTime? from = null, DateTime? to = null) => new(new[] { 5 }, new[] { _store }, from, to);

        private async Task<int> BuyAsync(int project, int? supplier, params (int Product, decimal Qty, decimal Rate, decimal? Trucks)[] lines)
        {
            var purchases = new DirectPurchaseService(Uow(), As("site"), null, _projects);
            var dto = new DirectPurchaseEditDto
            {
                PurchaseDate = Today, ProjectId = project, WarehouseId = project == 6 ? WarehouseId : 0, SupplierId = supplier,
                VendorName = supplier is null ? "Rahim Hardware" : null, CashAccountCode = "CASH",
                Payment = supplier is null ? Enums.DirectPurchasePayment.Cash : Enums.DirectPurchasePayment.Credit
            };
            foreach (var (product, qty, rate, trucks) in lines)
                dto.Lines.Add(new DirectPurchaseLineEditDto { ProductId = product, Quantity = qty, UnitPrice = rate, TruckCount = trucks });
            var id = await purchases.SaveAsync(dto);
            await purchases.PostAsync(id);
            return id;
        }

        private PurchasingService Orders() => new(Uow(), As("buyer"), null, _projects);
        private ReceivingService Receive() => new(Uow(), As("store"), _projects);
        private OrderPaymentService Payments() => new(Uow(), As("clerk"), null, null);

        private async Task PayAsync(int order, decimal amount, DateTime date) =>
            await Payments().RecordPaymentAsync(new OrderPaymentEditDto { OrderId = order, PaymentDate = date, Amount = amount, CashAccountCode = "CASH" });

        /// <summary>Receives (and posts) the given quantity of the goods through the default store of the form.</summary>
        private async Task<int> ReceivedAsync(int order, decimal quantity)
        {
            var form = await Receive().NewForOrderAsync(order);
            var products = (await Purchasing().GetOrderAsync(order))!.Lines.ToDictionary(l => l.Id, l => l.ProductId);
            foreach (var l in form.Lines) l.DeliveredQuantity = products[l.OrderLineId] == ProductId ? quantity : 0;
            var id = await Receive().SaveAsync(form);
            var saved = (await Receive().GetAsync(id))!;
            await Receive().InspectAsync(new InspectionDto { Id = id, Lines = saved.Lines.Select(l => new InspectionLineDto { LineId = l.Id, AcceptedQuantity = l.DeliveredQuantity }).ToList() });
            await Receive().PostAsync(id);
            return id;
        }

        [Fact]
        public async Task An_order_for_a_project_paid_ahead_counts_the_part_not_received_yet()
        {
            var order = await ApprovedOrderAsync();   // 10 x 5 + 1 service x 100 = 150
            await Orders().SetOrderProjectAsync(order, 5);
            Assert.Equal("P1 - Mirpur", (await Orders().GetOrderAsync(order))!.ProjectLabel);
            Assert.Empty(await Report().OrdersPaidAheadAsync(P1()));   // nothing paid yet

            await PayAsync(order, 100, Today.AddDays(-10));
            await PayAsync(order, 50, Today.AddDays(-2));
            var cancelled = await Payments().RecordPaymentAsync(new OrderPaymentEditDto { OrderId = order, PaymentDate = Today, Amount = 999, CashAccountCode = "CASH" });
            await Payments().CancelPaymentAsync(cancelled, "typo");

            var row = Assert.Single(await Report().OrdersPaidAheadAsync(P1()));
            Assert.Equal((150m, 150m, 0m, 150m, 150m, 0m), (row.OrderTotal, row.Paid, row.Received, row.AheadAtEnd, row.AheadChange, row.AheadAtStart));
            Assert.Equal(2, row.Payments.Count);
            Assert.Empty(await Report().OrdersPaidAheadAsync(new ProjectMaterialFilter(new[] { 6 }, Array.Empty<int>())));

            // The first delivery goes to the project's site store by default and is counted as bought there.
            Assert.Equal(_store, (await Receive().NewForOrderAsync(order)).WarehouseId);
            await ReceivedAsync(order, 4);
            row = Assert.Single(await Report().OrdersPaidAheadAsync(P1()));
            Assert.Equal((20m, 130m, 130m), (row.Received, row.AheadAtEnd, row.StillToReceive));
            Assert.Equal(20m, (await Report().PurchaseLinesAsync(P1())).Sum(l => l.Amount));

            // A period from five days ago: 100 was paid ahead before it, 50 paid in it, 20 received in it -> ahead rose by 30.
            row = Assert.Single(await Report().OrdersPaidAheadAsync(P1(Today.AddDays(-5))));
            Assert.Equal((100m, 130m, 30m), (row.AheadAtStart, row.AheadAtEnd, row.AheadChange));
            Assert.Equal(50m, Assert.Single(row.Payments).Amount);
            // Up to before the first payment: nothing.
            Assert.Empty(await Report().OrdersPaidAheadAsync(P1(null, Today.AddDays(-11))));
        }

        [Fact]
        public async Task Bought_lines_count_a_projects_order_in_full_once_approved_and_not_its_receipts_again()
        {
            await BuyAsync(5, null, (ProductId, 3, 7, null));                 // direct purchase: 21
            await Orders().SaveOrderAsync(new OrderEditDto { SupplierId = SupplierId, ExpectedDate = Today, ProjectId = 5,
                Lines = { new OrderLineEditDto { ProductId = ProductId, Quantity = 77, UnitPrice = 5 } } });   // a draft does not count
            var order = await ApprovedOrderAsync();                           // 10 x 5 + 1 service x 100
            Assert.Equal(21m, (await Report().BoughtLinesAsync(P1())).Sum(l => l.Amount));   // no project on it yet
            await Orders().SetOrderProjectAsync(order, 5);
            Assert.Equal(171m, (await Report().BoughtLinesAsync(P1())).Sum(l => l.Amount));

            await ReceivedAsync(order, 4);
            var lines = await Report().BoughtLinesAsync(P1());
            Assert.Equal(171m, lines.Sum(l => l.Amount));                     // receiving changes nothing
            var goods = lines.Single(l => l.Source == "Purchase order" && l.ProductId == ProductId);
            Assert.Equal((10m, 5m, 50m, 4m, 5), (goods.Quantity, goods.Rate, goods.Amount, goods.Received!.Value, goods.ProjectId!.Value));
            Assert.Equal(41m, (await Report().PurchaseLinesAsync(P1())).Sum(l => l.Amount));   // received: 21 + 4 x 5
            Assert.Empty(await Report().BoughtLinesAsync(P1(Today.AddDays(1))));
            Assert.Empty(await Report().BoughtLinesAsync(new ProjectMaterialFilter(new[] { 6 }, Array.Empty<int>())));

            // Closed short: only what came.
            await Orders().CloseOrderAsync(order, "The rest will not come");
            Assert.Equal(41m, (await Report().BoughtLinesAsync(P1())).Sum(l => l.Amount));
        }

        [Fact]
        public async Task Bought_lines_count_receipts_into_the_site_store_on_an_order_without_a_project()
        {
            await PostedReceiptAsync(await ApprovedOrderAsync(), 4);
            var line = Assert.Single(await Report().BoughtLinesAsync(new ProjectMaterialFilter(new[] { 5 }, new[] { _store, WarehouseId })), l => l.IsStocked);
            Assert.Equal(("Goods receipt", 20m), (line.Source, line.Amount));
        }

        [Fact]
        public async Task An_order_for_a_project_is_not_received_into_another_projects_store_nor_set_to_a_closed_project()
        {
            using (var db = Db())
            {
                var w = new Warehouse { Code = "SITE-P3", Name = "Site store - P3" };
                db.Add(w);
                db.SaveChanges();
                _projects.Add(new ProjectLookupDto(7, "P3", "Gulshan", w.Id, "Running", true));
                _projects.Add(new ProjectLookupDto(8, "P4", "Done", null, "Completed", true));
            }
            var order = await ApprovedOrderAsync();
            await Orders().SetOrderProjectAsync(order, 5);
            await Refused(() => Orders().SetOrderProjectAsync(order, 8), "closed");
            var form = await Receive().NewForOrderAsync(order);
            form.WarehouseId = _projects.GetAsync(7).Result!.WarehouseId!.Value;
            await Refused(() => Receive().SaveAsync(form), "store of project P3");
            form.WarehouseId = WarehouseId;   // a general store is fine
            await Receive().SaveAsync(form);
            await Orders().SetOrderProjectAsync(order, null);
            Assert.Null((await Orders().GetOrderAsync(order))!.ProjectId);
        }

        [Fact]
        public async Task Purchase_lines_cover_the_projects_purchases_and_receipts_into_their_stores()
        {
            await BuyAsync(5, null, (ProductId, 10, 5, null), (ServiceId, 1, 30, null));
            await BuyAsync(5, SupplierId, (ProductId, 20, 6, 2));
            await BuyAsync(6, null, (ProductId, 99, 1, null));   // another project
            var reversed = await BuyAsync(5, null, (ProductId, 3, 7, null));
            await new DirectPurchaseService(Uow(), As("site"), null, _projects).ReverseAsync(reversed, "Entered twice");

            var lines = await Report().PurchaseLinesAsync(P1());
            Assert.Equal(3, lines.Count);
            var shop = lines.First(l => l.ProductId == ProductId && !l.HasSupplier);
            Assert.Equal(("Rahim Hardware", 10m, 5m, 50m, 5), (shop.Seller, shop.Quantity, shop.Rate, shop.Amount, shop.ProjectId!.Value));
            var credit = lines.Single(l => l.HasSupplier);
            Assert.Equal(("Seven Traders", 2m, "Direct purchase"), (credit.Seller, credit.Trucks!.Value, credit.Source));
            Assert.False(lines.Single(l => l.ProductId == ServiceId).IsStocked);

            // A goods receipt counts when it went into one of the stores (here the main warehouse stands in for one).
            await PostedReceiptAsync(await ApprovedOrderAsync(), 4);
            var withMain = await Report().PurchaseLinesAsync(new ProjectMaterialFilter(new[] { 5 }, new[] { _store, WarehouseId }));
            var receipt = withMain.Single(l => l.Source == "Goods receipt");
            Assert.Equal((4m, 5m, 20m, (int?)null), (receipt.Quantity, receipt.Rate, receipt.Amount, receipt.ProjectId));
            Assert.Empty(await Report().PurchaseLinesAsync(P1(Today.AddDays(1))));
        }

        [Fact]
        public async Task Issue_lines_and_the_store_balance()
        {
            await BuyAsync(5, null, (ProductId, 100, 5, null));
            var documents = new StockDocumentService(Uow(), As("site"), _projects);
            var issue = await documents.SaveIssueAsync(new IssueEditDto { ProjectId = 5, IssueDate = Today, WorkArea = "Roof slab", Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 40 } } });
            await documents.PostIssueAsync(issue);
            await documents.SaveIssueAsync(new IssueEditDto { ProjectId = 5, IssueDate = Today, Lines = { new IssueLineEditDto { ProductId = ProductId, Quantity = 5 } } });   // a draft

            var used = Assert.Single(await Report().IssueLinesAsync(P1()));
            Assert.Equal(("Roof slab", 40m, 200m, "Project P1"), (used.WorkArea, used.Quantity, used.Value, used.IssuedTo));
            Assert.Empty(await Report().IssueLinesAsync(new ProjectMaterialFilter(new[] { 6 }, Array.Empty<int>())));

            var row = Assert.Single(await Report().BalanceAsync(_store, Today, Today));
            Assert.Equal((0m, 100m, 40m, 0m, 60m, 300m), (row.Opening, row.Received, row.Issued, row.Other, row.Closing, row.ClosingValue));
            var later = Assert.Single(await Report().BalanceAsync(_store, Today.AddDays(1), Today.AddDays(1)));
            Assert.Equal((60m, 0m, 60m), (later.Opening, later.Received, later.Closing));
        }
    }
}
