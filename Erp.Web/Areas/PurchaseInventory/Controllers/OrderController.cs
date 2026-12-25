using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.PurchaseInventory.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Erp.Web.Models;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    /// <summary>Purchase orders and order tracking.</summary>
    [Area("PurchaseInventory")]
    [Authorize(Policy = PurchaseInventoryPermissions.PoView)]
    public class OrderController : Controller
    {
        private const int BlankRows = 3;
        private readonly IPurchasingService _purchasing;
        private readonly IProductCatalogService _catalog;
        private readonly IOrderPaymentService _payments;
        private readonly Microsoft.AspNetCore.Authorization.IAuthorizationService _auth;

        public OrderController(IPurchasingService purchasing, IProductCatalogService catalog, IOrderPaymentService payments,
            Microsoft.AspNetCore.Authorization.IAuthorizationService auth)
        {
            _purchasing = purchasing;
            _catalog = catalog;
            _payments = payments;
            _auth = auth;
        }

        private async Task<bool> MayAsync(string permission) => (await _auth.AuthorizeAsync(User, permission)).Succeeded;

        [HttpGet]
        public async Task<IActionResult> Index(PurchaseOrderStatus? status, string? term, OrderFilter filter = OrderFilter.All)
        {
            ViewBag.Status = status;
            ViewBag.Term = term;
            ViewBag.Filter = filter;
            return View(await _purchasing.ListOrdersAsync(status, term, filter));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _purchasing.GetOrderAsync(id);
            if (dto is null) return NotFound();
            if (await MayAsync(PurchaseInventoryPermissions.InvoiceView)) ViewBag.Money = await _payments.GetAsync(id);
            ViewBag.Projects = await _purchasing.ListProjectsAsync();
            return View(dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> SetProject(int id, int? projectId) =>
            Act(id, () => _purchasing.SetOrderProjectAsync(id, projectId), projectId is > 0 ? "Project set: payments on this order count in its spending." : "Project removed.");

        // ------------------------------------------------ payments and the bill for the whole order

        /// <summary>Every payment on the orders by date, and the agreed advances still to pay.</summary>
        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.InvoiceView)]
        public async Task<IActionResult> Payments(PaymentFilter filter)
        {
            ViewBag.Filter = filter;
            ViewBag.Suppliers = await _purchasing.ListSuppliersAsync();
            ViewBag.Products = await _catalog.ListProductsAsync(null, null, activeOnly: false);
            return View(await _payments.ListPaymentsAsync(filter));
        }

        /// <summary>Records a payment and, for someone who may send to Accounting, sends it at once.</summary>
        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public async Task<IActionResult> Pay(OrderPaymentEditDto dto)
        {
            ModelState.Clear();
            try
            {
                var paymentId = await _payments.RecordPaymentAsync(dto);
                TempData["Success"] = "Payment recorded.";
                if (await MayAsync(PurchaseInventoryPermissions.PostingManage))
                {
                    try { await _payments.SendPaymentAsync(paymentId); TempData["Success"] = "Payment recorded and sent to Accounting (a draft payment voucher)."; }
                    catch (PiDomainException ex) { TempData["Error"] = "Payment recorded, but not sent to Accounting: " + ex.Message; }
                }
            }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id = dto.OrderId });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PostingManage)]
        public Task<IActionResult> SendPayment(int id, int paymentId) =>
            Act(id, () => _payments.SendPaymentAsync(paymentId), "Payment sent to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public Task<IActionResult> CancelPayment(int id, int paymentId, string reason) =>
            Act(id, () => _payments.CancelPaymentAsync(paymentId, reason), "Payment cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public async Task<IActionResult> BillUpfront(UpfrontBillEditDto dto)
        {
            ModelState.Clear();
            try
            {
                await _payments.BillUpfrontAsync(dto);
                TempData["Success"] = "The whole order is billed. Deliveries now clear goods paid for, not received; no invoice is entered per delivery.";
                if (await MayAsync(PurchaseInventoryPermissions.PostingManage))
                {
                    try { await _payments.SendUpfrontBillAsync(dto.OrderId); TempData["Success"] += " The bill was sent to Accounting."; }
                    catch (PiDomainException ex) { TempData["Error"] = "Billed, but not sent to Accounting: " + ex.Message; }
                }
            }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id = dto.OrderId });
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PostingManage)]
        public Task<IActionResult> SendUpfrontBill(int id) => Act(id, () => _payments.SendUpfrontBillAsync(id), "Bill sent to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.InvoiceManage)]
        public Task<IActionResult> CancelUpfrontBill(int id) => Act(id, () => _payments.CancelUpfrontBillAsync(id), "The bill for the whole order was taken back.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PostingManage)]
        public async Task<IActionResult> Settle(int id)
        {
            try
            {
                var matched = await _payments.SettleAsync(id);
                TempData[matched > 0 ? "Success" : "Error"] = matched > 0 ? $"{matched:N2} of the advance matched to the bills."
                    : "Nothing to match: a payment and a bill must both be posted in Accounting, with money left on each.";
            }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Print(int id)
        {
            var dto = await _purchasing.GetOrderAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Create()
        {
            var dto = new OrderEditDto();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Create(OrderEditDto dto) => await Save(dto);

        [HttpGet, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _purchasing.GetOrderForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> Edit(int id, OrderEditDto dto) { dto.Id = id; return await Save(dto); }

        private async Task<IActionResult> Save(OrderEditDto dto)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                var id = await _purchasing.SaveOrderAsync(dto);
                TempData["Success"] = "Purchase order saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(OrderEditDto dto)
        {
            ViewBag.Products = await _catalog.ListProductsAsync(null, null, activeOnly: true);
            ViewBag.Suppliers = await _purchasing.ListSuppliersAsync();
            ViewBag.Projects = await _purchasing.ListProjectsAsync();
            dto.Lines = dto.Lines.Where(l => l.ProductId != 0).ToList();
            for (var i = 0; i < BlankRows; i++) dto.Lines.Add(new OrderLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public async Task<IActionResult> FromRfq(int rfqId)
        {
            try
            {
                var id = await _purchasing.CreateOrderFromRfqAsync(rfqId);
                TempData["Success"] = "Draft purchase order created from the selected quotation.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (PiDomainException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction("Details", "Rfq", new { id = rfqId });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> Submit(int id) => Act(id, () => _purchasing.SubmitOrderAsync(id), "Submitted for approval.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoApprove)]
        public Task<IActionResult> Approve(int id) => Act(id, () => _purchasing.ApproveOrderAsync(id), "Order approved.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoApprove)]
        public Task<IActionResult> Reject(int id, string reason) => Act(id, () => _purchasing.RejectOrderAsync(id, reason), "Sent back to the buyer.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> MarkSent(int id) => Act(id, () => _purchasing.MarkOrderSentAsync(id), "Marked as sent to the supplier.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _purchasing.CancelOrderAsync(id, reason), "Order cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = PurchaseInventoryPermissions.PoManage)]
        public Task<IActionResult> Close(int id, string reason) => Act(id, () => _purchasing.CloseOrderAsync(id, reason), "Order closed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (PiDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
