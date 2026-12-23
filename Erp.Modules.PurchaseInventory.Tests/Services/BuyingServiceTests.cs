using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    public class PermissionTests
    {
        [Fact]
        public void Admin_is_not_granted_self_approval()
        {
            Assert.DoesNotContain(PurchaseInventoryPermissions.SelfApprove, PurchaseInventoryPermissions.AdminDefaults);
            Assert.Equal(PurchaseInventoryPermissions.All.Count - 1, PurchaseInventoryPermissions.AdminDefaults.Count());
        }
    }

    public class CatalogServiceTests : ServiceTestBase
    {
        private ProductDto NewProduct(string code) => new() { Code = code, Name = "Bolt", CategoryId = CategoryId, UnitOfMeasureId = UnitId, PurchasePrice = 2, SalePrice = 3 };

        [Fact]
        public async Task Price_history_is_written_only_when_a_price_changes()
        {
            var id = await Catalog().SaveProductAsync(NewProduct("B1"));
            Assert.Equal(2, (await Catalog().GetPriceHistoryAsync(id)).Count);

            var product = (await Catalog().GetProductAsync(id))!;
            product.Name = "Bolt M8";
            await Catalog().SaveProductAsync(product);
            Assert.Equal(2, (await Catalog().GetPriceHistoryAsync(id)).Count);

            product.PurchasePrice = 2.5m;
            await Catalog().SaveProductAsync(product);
            var history = await Catalog().GetPriceHistoryAsync(id);
            Assert.Equal(3, history.Count);
            Assert.Equal(2.5m, history[0].Amount);
        }

        [Fact]
        public async Task Duplicate_codes_and_missing_permission_are_refused()
        {
            await Refused(() => Catalog().SaveProductAsync(NewProduct("A")), "already exists");
            await Refused(() => Catalog(As("x", PurchaseInventoryPermissions.ProductManage)).SaveProductAsync(NewProduct("B2")), "permission");
        }

        [Fact]
        public async Task A_product_has_one_preferred_supplier()
        {
            await Catalog().SaveProductSupplierAsync(new SupplierProductDto { ProductId = ProductId, SupplierId = SupplierId, IsPreferred = true });
            await Catalog().SaveProductSupplierAsync(new SupplierProductDto { ProductId = ProductId, SupplierId = OtherSupplierId, IsPreferred = true });
            var links = await Catalog().ListProductSuppliersAsync(ProductId);
            Assert.Equal(OtherSupplierId, Assert.Single(links, l => l.IsPreferred).SupplierId);
            await Refused(() => Catalog().SaveProductSupplierAsync(new SupplierProductDto { ProductId = ProductId, SupplierId = SupplierId }), "already linked");
        }

        [Fact]
        public async Task Without_accounting_prospects_can_be_linked_ordered_and_approved()
        {
            Assert.True(Catalog().SuppliersAvailable);
            await Catalog().SaveProductSupplierAsync(new SupplierProductDto { ProductId = ProductId, SupplierId = SupplierId, LastPrice = 4 });
            Assert.Contains(await Catalog().SearchSuppliersAsync("Seven"), s => s.Id == SupplierId && s.IsProspect);

            var orderId = await ApprovedOrderAsync();
            Assert.Equal(PurchaseOrderStatus.Approved, (await Purchasing().GetOrderAsync(orderId))!.Status);
            // No Accounting: the supplier stays a prospect until an order is approved with Accounting present (or an invoice is sent).
            Assert.Equal(SupplierStage.Prospect, (await Directory().GetAsync(SupplierId))!.Stage);
        }

        [Fact]
        public async Task Directory_saves_contacts_gives_codes_and_refuses_duplicates()
        {
            var id = await Directory().SaveAsync(new SupplierEditDto
            {
                Name = "Nine Metals", PaymentTermsDays = 10,
                Contacts = { new SupplierContactDto { Name = "Rahim", Phone = "017" }, new SupplierContactDto { Name = "Karim", IsPrimary = true }, new SupplierContactDto { Name = " " } }
            });
            var saved = (await Directory().GetAsync(id))!;
            Assert.Equal("SUP-00001", saved.Code);
            Assert.Equal(SupplierStage.Prospect, saved.Stage);
            Assert.Equal(2, saved.Contacts.Count);
            Assert.Equal("Karim", Assert.Single(saved.Contacts, c => c.IsPrimary).Name);
            Assert.Equal("SUP-00002", (await Directory().GetAsync(await Directory().SaveAsync(new SupplierEditDto { Name = "Ten" })))!.Code);
            await Refused(() => Directory().SaveAsync(new SupplierEditDto { Code = "s7", Name = "Copy" }), "already used");
            await Refused(() => Directory().SaveAsync(new SupplierEditDto { Name = "Two primaries",
                Contacts = { new SupplierContactDto { Name = "A", IsPrimary = true }, new SupplierContactDto { Name = "B", IsPrimary = true } } }), "primary");
            await Refused(() => Directory(As("viewer", PurchaseInventoryPermissions.SupplierManage)).SaveAsync(new SupplierEditDto { Name = "X" }), "permission");

            var list = await Directory().ListAsync("Karim", null, includeInactive: false);
            Assert.Equal(id, Assert.Single(list).Id);
        }

        [Fact]
        public async Task An_inactive_supplier_cannot_be_ordered_from()
        {
            await Directory().SetActiveAsync(SupplierId, false);
            await Refused(() => ApprovedOrderAsync(), "active supplier");
        }

        [Fact]
        public async Task Unit_and_stocked_flag_freeze_once_there_is_stock_history()
        {
            await PostedReceiptAsync(await ApprovedOrderAsync(), 2);
            var product = (await Catalog().GetProductAsync(ProductId))!;
            product.IsStocked = false;
            await Refused(() => Catalog().SaveProductAsync(product), "stock history");
        }
    }

    public class ProcurementServiceTests : ServiceTestBase
    {
        private async Task<int> SentRfqAsync()
        {
            var id = await Procurement().SaveRfqAsync(new RfqEditDto
            {
                Title = "Goods", ResponseDueDate = Today.AddDays(5), SupplierIds = { SupplierId, OtherSupplierId },
                Lines = { new RfqLineEditDto { ProductId = ProductId, Quantity = 10 } }
            });
            await Procurement().SendAsync(id);
            return id;
        }

        private async Task<int> QuoteAsync(int rfqId, int supplierId, decimal price)
        {
            var form = (await Procurement().GetQuotationAsync(rfqId, null, supplierId))!;
            form.LeadTimeDays = 4;
            form.Lines[0].UnitPrice = price;
            return await Procurement().SaveQuotationAsync(form);
        }

        [Fact]
        public async Task Compare_award_and_order_once()
        {
            var rfq = await SentRfqAsync();
            await QuoteAsync(rfq, SupplierId, 6);
            var cheaper = await QuoteAsync(rfq, OtherSupplierId, 4);

            var comparison = (await Procurement().GetComparisonAsync(rfq))!;
            Assert.Equal(cheaper, Assert.Single(comparison.Quotations, q => q.IsLowestTotal).QuotationId);

            await Refused(() => Procurement(As("x", PurchaseInventoryPermissions.RfqAward)).AwardAsync(rfq, cheaper, "cheapest"), "permission");
            await Procurement().AwardAsync(rfq, cheaper, "cheapest");

            var link = Assert.Single(await Catalog().ListProductSuppliersAsync(ProductId));
            Assert.Equal((OtherSupplierId, 4m, 4), (link.SupplierId, link.LastPrice, link.LeadTimeDays));

            var orderId = await Purchasing().CreateOrderFromRfqAsync(rfq);
            var order = (await Purchasing().GetOrderAsync(orderId))!;
            Assert.Equal((OtherSupplierId, 40m, Today.AddDays(4)), (order.SupplierId, order.Total, order.ExpectedDate));
            await Refused(() => Purchasing().CreateOrderFromRfqAsync(rfq), "already");
        }
    }

    public class PurchasingServiceTests : ServiceTestBase
    {
        [Fact]
        public async Task An_order_can_be_entered_with_an_earlier_date_and_received_from_then_on()
        {
            var past = Today.AddDays(-15);
            var id = await Purchasing().SaveOrderAsync(new OrderEditDto
            {
                SupplierId = SupplierId, OrderDate = past, ExpectedDate = past.AddDays(2),
                Lines = { new OrderLineEditDto { ProductId = ProductId, Quantity = 10, UnitPrice = 5 } }
            });
            var edit = (await Purchasing().GetOrderForEditAsync(id))!;
            Assert.Equal(past, edit.OrderDate);
            edit.OrderDate = past.AddDays(1);
            await Purchasing().SaveOrderAsync(edit);
            Assert.Equal(past.AddDays(1), (await Purchasing().GetOrderAsync(id))!.OrderDate);
            edit.OrderDate = Today.AddDays(1);
            await Refused(() => Purchasing().SaveOrderAsync(edit), "future");

            await Purchasing().SubmitOrderAsync(id);
            await Purchasing(As("boss")).ApproveOrderAsync(id);
            var receipt = await Receiving().NewForOrderAsync(id);
            receipt.WarehouseId = WarehouseId;
            foreach (var l in receipt.Lines) l.DeliveredQuantity = 10;
            receipt.ReceiptDate = past;
            await Refused(() => Receiving().SaveAsync(receipt), "before the order date");
            receipt.ReceiptDate = past.AddDays(3);
            Assert.True(await Receiving().SaveAsync(receipt) > 0);
        }

        private async Task<int> SubmittedRequisitionAsync()
        {
            var id = await Purchasing(As("asker")).SaveRequisitionAsync(new RequisitionEditDto
            {
                Title = "Workshop", NeededBy = Today.AddDays(3), Lines = { new RequisitionLineEditDto { ProductId = ProductId, Quantity = 10 } }
            });
            await Purchasing(As("asker")).SubmitRequisitionAsync(id);
            return id;
        }

        [Fact]
        public async Task Nobody_approves_their_own_requisition_or_order_by_default()
        {
            var requisition = await SubmittedRequisitionAsync();
            await Refused(() => Purchasing(As("asker")).ApproveRequisitionAsync(requisition), "someone else");
            await Purchasing(As("boss")).ApproveRequisitionAsync(requisition);

            var order = await Purchasing(As("buyer")).CreateOrderFromRequisitionAsync(requisition, SupplierId);
            await Purchasing(As("buyer")).SubmitOrderAsync(order);
            await Refused(() => Purchasing(As("buyer")).ApproveOrderAsync(order), "someone else");
        }

        [Fact]
        public async Task An_order_reserves_the_requisition_and_cancelling_gives_it_back()
        {
            var requisition = await SubmittedRequisitionAsync();
            await Refused(() => Purchasing().CreateOrderFromRequisitionAsync(requisition, SupplierId), "approved");
            await Purchasing(As("boss")).ApproveRequisitionAsync(requisition);

            var order = await Purchasing().CreateOrderFromRequisitionAsync(requisition, SupplierId);
            Assert.Equal(50m, (await Purchasing().GetOrderAsync(order))!.Total);   // priced from the product
            Assert.Equal(10m, (await Purchasing().GetRequisitionAsync(requisition))!.Lines[0].OrderedQuantity);
            await Refused(() => Purchasing().CreateOrderFromRequisitionAsync(requisition, SupplierId));

            // Editing the draft order keeps the requisition in step.
            var edit = (await Purchasing().GetOrderForEditAsync(order))!;
            edit.Lines[0].Quantity = 6;
            await Purchasing().SaveOrderAsync(edit);
            Assert.Equal(6m, (await Purchasing().GetRequisitionAsync(requisition))!.Lines[0].OrderedQuantity);

            await Purchasing().CancelOrderAsync(order, "changed plans");
            var after = (await Purchasing().GetRequisitionAsync(requisition))!;
            Assert.Equal((0m, RequisitionStatus.Approved), (after.Lines[0].OrderedQuantity, after.Status));
        }

        [Fact]
        public async Task Order_numbers_follow_each_other()
        {
            var first = (await Purchasing().GetOrderAsync(await ApprovedOrderAsync()))!;
            var second = (await Purchasing().GetOrderAsync(await ApprovedOrderAsync()))!;
            Assert.Equal($"PO-{Today.Year}-0001", first.Number);
            Assert.Equal($"PO-{Today.Year}-0002", second.Number);
        }
    }
}
