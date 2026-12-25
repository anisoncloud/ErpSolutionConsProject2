using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Entities;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.PurchaseInventory.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.PurchaseInventory.Services
{
    /// <summary>
    /// Paying a supplier against a purchase order (usually in full, before the goods come) and, if the supplier bills the whole order at
    /// once, its upfront bill. Goods then come in installments as ordinary receipts against the order, into any store (a construction
    /// site store too). Two ways to bill:
    /// <list type="bullet">
    /// <item>Per delivery (the usual way): each receipt is billed by a supplier invoice; the payment stays the supplier's advance in
    /// Accounting and is matched to those bills.</item>
    /// <item>Upfront: one bill for the whole order (Dr goods paid for, not received / Cr supplier), matched to the payment; each receipt
    /// then clears goods paid for, not received instead of received-not-invoiced, and no invoice is entered per receipt.</item>
    /// </list>
    /// Recording needs <see cref="PurchaseInventoryPermissions.InvoiceManage"/>; sending to Accounting and matching
    /// <see cref="PurchaseInventoryPermissions.PostingManage"/> (and Accounting's own permissions).
    /// </summary>
    public interface IOrderPaymentService
    {
        Task<OrderMoneyDto?> GetAsync(int orderId);
        /// <summary>The payments on all orders by date, and the agreed advances still to pay.</summary>
        Task<PaymentRegisterDto> ListPaymentsAsync(PaymentFilter filter);
        Task<int> RecordPaymentAsync(OrderPaymentEditDto dto);
        /// <summary>Sends the payment to Accounting as a draft payment voucher. Safe to repeat.</summary>
        Task SendPaymentAsync(int paymentId);
        Task CancelPaymentAsync(int paymentId, string reason);
        Task BillUpfrontAsync(UpfrontBillEditDto dto);
        /// <summary>Sends the upfront bill as a draft purchase voucher. Safe to repeat.</summary>
        Task SendUpfrontBillAsync(int orderId);
        Task CancelUpfrontBillAsync(int orderId);
        /// <summary>Matches the order's posted payments to its posted bills, oldest first. Returns the amount matched now.</summary>
        Task<decimal> SettleAsync(int orderId);
    }

    public class OrderPaymentService : IOrderPaymentService
    {
        private const string Module = AccountingPostingService.Module;
        private readonly IPurchaseInventoryUnitOfWork _uow;
        private readonly IPurchaseInventoryUserContext _user;
        private readonly IPurchaseAccountingGateway? _accounting;
        private readonly ISupplierPartyService? _supplierParties;

        public OrderPaymentService(IPurchaseInventoryUnitOfWork uow, IPurchaseInventoryUserContext user, IPurchaseAccountingGateway? accounting = null,
            ISupplierPartyService? supplierParties = null)
        {
            _uow = uow;
            _user = user;
            _accounting = accounting;
            _supplierParties = supplierParties;
        }

        public static string PaymentKey(int id) => $"SP:{id}";
        public static string UpfrontBillKey(int orderId, string billNo) => $"POB:{orderId}:{billNo}";

        private void Require(string permission)
        {
            if (!_user.HasPermission(permission)) throw new PiDomainException("You do not have permission to do this.");
        }

        private IPurchaseAccountingGateway Gateway => _accounting ?? throw new PiDomainException("Accounting is not available.");

        private async Task<PurchaseOrder> LoadOrderAsync(int id, bool track = true)
        {
            var q = _uow.PurchaseOrders.Query().Include(o => o.Lines).Where(o => o.Id == id && !o.IsDeleted);
            if (!track) q = q.AsNoTracking();
            return await q.FirstOrDefaultAsync() ?? throw new PiDomainException("The purchase order was not found.");
        }

        private async Task<List<SupplierInvoice>> InvoicesAsync(int orderId) =>
            await _uow.SupplierInvoices.Query().AsNoTracking().Include(i => i.Lines)
                .Where(i => i.OrderId == orderId && !i.IsDeleted && i.Status != SupplierInvoiceStatus.Cancelled)
                .OrderBy(i => i.InvoiceDate).ThenBy(i => i.Id).ToListAsync();

        private async Task<List<SupplierPayment>> PaymentsAsync(int orderId) =>
            await _uow.SupplierPayments.Query().AsNoTracking().Where(p => p.OrderId == orderId && !p.IsDeleted)
                .OrderBy(p => p.PaymentDate).ThenBy(p => p.Id).ToListAsync();

        /// <summary>The order's bills as Accounting knows them: the upfront bill first, then the invoices (approved only).</summary>
        private static List<string> BillKeys(PurchaseOrder order, IEnumerable<SupplierInvoice> invoices) =>
            (order.IsBilledUpfront ? new[] { UpfrontBillKey(order.Id, order.UpfrontBillNo!) } : Array.Empty<string>())
            .Concat(invoices.Where(i => i.Status == SupplierInvoiceStatus.Approved).Select(i => SupplierInvoiceService.Key(i.Id))).ToList();

        private async Task RequireNoLiveVoucherAsync(string key, string what)
        {
            if (_accounting is null) return;
            var found = await _accounting.FindAsync(Module, new[] { key });
            if (found.Values.Any(v => v.Status != "Reversed"))
                throw new PiDomainException($"Accounting holds a voucher for this {what}. Delete the draft or reverse it there first.");
        }

        private async Task<int> PartyAsync(int supplierId) =>
            await _uow.ExecuteInTransactionAsync(() => SupplierPromotion.EnsureAsync(_uow, _supplierParties, supplierId, _user.UserName))
            ?? throw new PiDomainException("This supplier is not known to Accounting yet.");

        // ================================================================ reading

        public async Task<OrderMoneyDto?> GetAsync(int orderId)
        {
            var order = await _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted);
            if (order is null) return null;
            var invoices = await InvoicesAsync(orderId);
            var payments = await PaymentsAsync(orderId);
            var taxCodes = _accounting is null ? Array.Empty<PurchaseTaxCodeDto>() : await _accounting.ListPurchaseTaxCodesAsync();

            var dto = new OrderMoneyDto
            {
                OrderId = order.Id, OrderNumber = order.Number, SupplierId = order.SupplierId, Status = order.Status, OrderTotal = order.Total,
                ReceivedValue = order.Lines.Sum(l => l.ReceivedValue), IsBilledUpfront = order.IsBilledUpfront,
                UpfrontVatCode = order.UpfrontVatCodeId is int vat ? taxCodes.FirstOrDefault(c => c.Id == vat) is { } c ? $"{c.Code} ({c.RatePercent:0.##}%)" : $"#{vat}" : null,
                AccountingAvailable = _accounting is not null, TaxCodes = taxCodes,
                CashAccounts = _accounting is null ? Array.Empty<PostingAccountDto>() : await _accounting.ListCashAccountsAsync(),
                AdvanceAgreed = order.AdvanceAmount, AdvanceDueDate = order.AdvanceDueDate,
                Payments = payments.Select(p => new OrderPaymentRowDto
                {
                    Id = p.Id, Number = p.Number, PaymentDate = p.PaymentDate, Amount = p.Amount, CashAccountCode = p.CashAccountCode, Reference = p.Reference,
                    Notes = p.Notes, Status = p.Status, CancelReason = p.CancelReason, CreatedBy = p.CreatedBy
                }).ToList()
            };
            MarkPayments(dto.Payments, order.Total, (await FirstReceiptsAsync(new[] { orderId })).TryGetValue(orderId, out var first) ? first : null);
            if (order.IsBilledUpfront)
                dto.Bills.Add(new OrderBillRowDto
                {
                    IsUpfront = true, Number = order.Number, SupplierBillNo = order.UpfrontBillNo!, Date = order.UpfrontBillDate!.Value, Amount = order.Total,
                    Status = "Whole order"
                });
            dto.Bills.AddRange(invoices.Select(i => new OrderBillRowDto
            {
                InvoiceId = i.Id, Number = i.Number, SupplierBillNo = i.SupplierInvoiceNo, Date = i.InvoiceDate, Amount = i.Total, Status = i.Status.ToString()
            }));
            dto.CanBillUpfront = !order.IsBilledUpfront && order.Status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent
                                 && order.Lines.All(l => l.ReceivedQuantity == 0) && invoices.Count == 0;

            if (_accounting is not null)
            {
                var billKeys = dto.Bills.Select(b => b.IsUpfront ? UpfrontBillKey(order.Id, b.SupplierBillNo) : SupplierInvoiceService.Key(b.InvoiceId!.Value)).ToList();
                var keys = payments.Select(p => PaymentKey(p.Id)).Concat(billKeys).ToList();
                var vouchers = await _accounting.FindAsync(Module, keys);
                var open = await _accounting.OpenAmountsAsync(Module, keys);
                foreach (var p in dto.Payments)
                    if (vouchers.TryGetValue(PaymentKey(p.Id), out var v))
                        (p.VoucherId, p.VoucherNo, p.VoucherStatus, p.Unmatched) = (v.VoucherId, v.VoucherNo, v.Status, open.GetValueOrDefault(PaymentKey(p.Id))?.Outstanding);
                for (var i = 0; i < dto.Bills.Count; i++)
                    if (vouchers.TryGetValue(billKeys[i], out var v))
                        (dto.Bills[i].VoucherId, dto.Bills[i].VoucherNo, dto.Bills[i].VoucherStatus, dto.Bills[i].Outstanding) =
                            (v.VoucherId, v.VoucherNo, v.Status, open.GetValueOrDefault(billKeys[i])?.Outstanding);
                dto.CanSettle = dto.Payments.Any(p => p.Status == SupplierPaymentStatus.Recorded && p.Unmatched > 0) && dto.Bills.Any(b => b.Outstanding > 0);
            }
            return dto;
        }

        /// <summary>The date of each order's first posted goods receipt; orders with none are left out.</summary>
        private async Task<Dictionary<int, DateTime>> FirstReceiptsAsync(IReadOnlyCollection<int> orderIds) =>
            (await _uow.GoodsReceipts.Query().AsNoTracking()
                .Where(r => orderIds.Contains(r.OrderId) && !r.IsDeleted && r.Status == GoodsReceiptStatus.Posted)
                .Select(r => new { r.OrderId, r.ReceiptDate }).ToListAsync())
            .GroupBy(r => r.OrderId).ToDictionary(g => g.Key, g => g.Min(r => r.ReceiptDate).Date);

        /// <summary>Sets each payment's kind and the balance after it. The rows are one order's payments, oldest first.</summary>
        private static void MarkPayments(IEnumerable<OrderPaymentRowDto> payments, decimal orderTotal, DateTime? firstReceipt)
        {
            var balance = orderTotal;
            foreach (var p in payments)
            {
                p.IsAdvance = firstReceipt is null || p.PaymentDate < firstReceipt;
                if (p.Status == SupplierPaymentStatus.Recorded) balance -= p.Amount;
                p.BalanceAfter = balance;
            }
        }

        public async Task<PaymentRegisterDto> ListPaymentsAsync(PaymentFilter filter)
        {
            Require(PurchaseInventoryPermissions.InvoiceView);
            var payments = await _uow.SupplierPayments.Query().AsNoTracking()
                .Where(p => !p.IsDeleted && p.Status == SupplierPaymentStatus.Recorded && (filter.SupplierId == null || p.SupplierId == filter.SupplierId))
                .OrderBy(p => p.PaymentDate).ThenBy(p => p.Id).ToListAsync();
            var paidOrders = payments.Select(p => p.OrderId).Distinct().ToList();
            var orders = await _uow.PurchaseOrders.Query().AsNoTracking().Include(o => o.Lines)
                .Where(o => !o.IsDeleted && (filter.SupplierId == null || o.SupplierId == filter.SupplierId)
                            && (filter.ProductId == null || o.Lines.Any(l => l.ProductId == filter.ProductId))
                            && (paidOrders.Contains(o.Id) || o.AdvanceAmount > 0))
                .ToListAsync();
            var orderIds = orders.Select(o => o.Id).ToList();
            var received = await FirstReceiptsAsync(orderIds);
            var productIds = orders.SelectMany(o => o.Lines).Select(l => l.ProductId).Distinct().ToList();
            var products = await _uow.Products.Query().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
            var suppliers = (await new SupplierLookup(_uow).GetByIdsAsync(orders.Select(o => o.SupplierId).Distinct().ToList())).ToDictionary(s => s.Id, s => s.Name);
            string Supplier(PurchaseOrder o) => suppliers.GetValueOrDefault(o.SupplierId) ?? $"Supplier #{o.SupplierId}";
            string Products(PurchaseOrder o) => string.Join(", ", o.Lines.OrderBy(l => l.Id).Select(l => products.GetValueOrDefault(l.ProductId) ?? "?"));

            var result = new PaymentRegisterDto();
            foreach (var o in orders)
            {
                // Every payment of the order is counted first, so that the balances are right whatever the dates asked for.
                var rows = payments.Where(p => p.OrderId == o.Id).Select(p => new PaymentRegisterRowDto
                {
                    Id = p.Id, Number = p.Number, PaymentDate = p.PaymentDate, Amount = p.Amount, CashAccountCode = p.CashAccountCode, Reference = p.Reference,
                    Notes = p.Notes, Status = p.Status, CreatedBy = p.CreatedBy, OrderId = o.Id, OrderNumber = o.Number, OrderTotal = o.Total,
                    SupplierName = Supplier(o), Products = Products(o)
                }).ToList();
                MarkPayments(rows, o.Total, received.TryGetValue(o.Id, out var first) ? first : null);
                result.Payments.AddRange(rows.Where(p => (filter.From == null || p.PaymentDate >= filter.From.Value.Date)
                    && (filter.To == null || p.PaymentDate <= filter.To.Value.Date) && (filter.Advance == null || p.IsAdvance == filter.Advance)));

                var paid = rows.Sum(p => p.Amount);
                if (o.AdvanceAmount > paid && o.Status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received)
                    result.AdvancesDue.Add(new AdvanceDueRowDto
                    {
                        OrderId = o.Id, OrderNumber = o.Number, SupplierName = Supplier(o), Products = Products(o), DueDate = o.AdvanceDueDate, Agreed = o.AdvanceAmount, Paid = paid
                    });
            }
            result.Payments = result.Payments.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id).ToList();
            result.AdvancesDue = result.AdvancesDue.OrderBy(a => a.DueDate ?? DateTime.MaxValue).ThenBy(a => a.OrderId).ToList();
            return result;
        }

        // ================================================================ payments

        public async Task<int> RecordPaymentAsync(OrderPaymentEditDto dto)
        {
            Require(PurchaseInventoryPermissions.InvoiceManage);
            var today = DateTime.Today;
            var by = _user.UserName;
            var order = await LoadOrderAsync(dto.OrderId, track: false);
            if (order.Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received))
                throw new PiDomainException("Only an approved order that is not closed or cancelled can be paid.");
            var cash = (dto.CashAccountCode ?? "").Trim();
            if (_accounting is not null && cash.Length > 0)
                cash = (await _accounting.ListCashAccountsAsync()).FirstOrDefault(a => string.Equals(a.Code, cash, StringComparison.OrdinalIgnoreCase))?.Code
                       ?? throw new PiDomainException($"Account {cash} is not an active cash or bank account.");

            return await StockLedger.InTransactionAsync(_uow, async () =>
            {
                var number = await DocumentNumbers.NextAsync(_uow, "SP", "SP", today, by);
                var payment = SupplierPayment.Create(number, order.Id, order.SupplierId, dto.PaymentDate, dto.Amount, cash, dto.Reference, dto.Notes, today, by);
                await _uow.SupplierPayments.AddAsync(payment);
                await _uow.SaveChangesAsync();
                return payment.Id;
            });
        }

        private async Task<SupplierPayment> LoadPaymentAsync(int id) =>
            await _uow.SupplierPayments.Query().FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted)
            ?? throw new PiDomainException("The payment was not found.");

        public async Task SendPaymentAsync(int paymentId)
        {
            Require(PurchaseInventoryPermissions.PostingManage);
            var gateway = Gateway;
            var payment = await LoadPaymentAsync(paymentId);
            if (payment.Status != SupplierPaymentStatus.Recorded) throw new PiDomainException("A cancelled payment is not sent.");
            var order = await LoadOrderAsync(payment.OrderId, track: false);
            var partyId = await PartyAsync(payment.SupplierId);
            try
            {
                await gateway.CreateDraftSupplierPaymentAsync(new SupplierPaymentVoucherRequest(Module, PaymentKey(payment.Id), partyId, payment.PaymentDate,
                    payment.CashAccountCode, payment.Amount, payment.Reference ?? payment.Number,
                    $"Payment {payment.Number} on order {order.Number}" + (payment.Notes is null ? "" : $" ({payment.Notes})")));
            }
            catch (AccountingRejectedException ex) { throw new PiDomainException($"{payment.Number}: {ex.Message}"); }
        }

        public async Task CancelPaymentAsync(int paymentId, string reason)
        {
            Require(PurchaseInventoryPermissions.InvoiceManage);
            await RequireNoLiveVoucherAsync(PaymentKey(paymentId), "payment");
            var payment = await LoadPaymentAsync(paymentId);
            payment.Cancel(reason, _user.UserName);
            await StockLedger.InTransactionAsync(_uow, async () => { await _uow.SaveChangesAsync(); return payment.Id; });
        }

        // ================================================================ upfront bill

        public async Task BillUpfrontAsync(UpfrontBillEditDto dto)
        {
            Require(PurchaseInventoryPermissions.InvoiceManage);
            var billNo = (dto.BillNo ?? "").Trim();
            await StockLedger.InTransactionAsync(_uow, async () =>
            {
                var order = await LoadOrderAsync(dto.OrderId);
                if (await _uow.SupplierInvoices.ExistsAsync(i => i.OrderId == order.Id && !i.IsDeleted && i.Status != SupplierInvoiceStatus.Cancelled))
                    throw new PiDomainException("A supplier invoice was already entered for this order: bill each receipt instead.");
                if (await _uow.GoodsReceipts.ExistsAsync(r => r.OrderId == order.Id && !r.IsDeleted && r.Status != GoodsReceiptStatus.Cancelled))
                    throw new PiDomainException("Goods were already received on this order: bill each receipt instead.");
                if (await _uow.SupplierInvoices.ExistsAsync(i => i.SupplierId == order.SupplierId && i.SupplierInvoiceNo == billNo && !i.IsDeleted && i.Status != SupplierInvoiceStatus.Cancelled)
                    || await _uow.PurchaseOrders.ExistsAsync(o => o.SupplierId == order.SupplierId && o.UpfrontBillNo == billNo && o.Id != order.Id && !o.IsDeleted))
                    throw new PiDomainException($"Bill {billNo} from this supplier was already entered.");
                order.BillUpfront(billNo, dto.BillDate, dto.VatCodeId, DateTime.Today, _user.UserName);
                await _uow.SaveChangesAsync();
                return order.Id;
            });
        }

        public async Task SendUpfrontBillAsync(int orderId)
        {
            Require(PurchaseInventoryPermissions.PostingManage);
            var gateway = Gateway;
            var order = await LoadOrderAsync(orderId, track: false);
            if (!order.IsBilledUpfront) throw new PiDomainException("This order has no bill for the whole order.");
            var settings = await _uow.PostingSettings.Query().AsNoTracking().FirstOrDefaultAsync() ?? throw new PiDomainException("Choose the posting accounts first.");
            settings.Validate();
            var lines = PostingBuilder.UpfrontBill(settings, order.Total);
            var partyId = await PartyAsync(order.SupplierId);
            try
            {
                var date = order.UpfrontBillDate!.Value;
                await gateway.CreateDraftPurchaseAsync(new PurchaseVoucherRequest(Module, UpfrontBillKey(order.Id, order.UpfrontBillNo!), partyId, date,
                    date.AddDays(order.PaymentTermsDays), order.UpfrontBillNo, $"Supplier bill {order.UpfrontBillNo} for the whole order {order.Number} (goods to be delivered)",
                    lines, order.UpfrontVatCodeId, null));
            }
            catch (AccountingRejectedException ex) { throw new PiDomainException(ex.Message); }
        }

        public async Task CancelUpfrontBillAsync(int orderId)
        {
            Require(PurchaseInventoryPermissions.InvoiceManage);
            var order = await LoadOrderAsync(orderId);
            if (!order.IsBilledUpfront) throw new PiDomainException("This order has no bill for the whole order.");
            // A posted or reversed receipt was (or will be) sent against goods paid for, not received.
            if (await _uow.GoodsReceipts.ExistsAsync(r => r.OrderId == orderId && !r.IsDeleted && (r.Status == GoodsReceiptStatus.Posted || r.Status == GoodsReceiptStatus.Reversed)))
                throw new PiDomainException("Goods were already received against the bill; it can no longer be taken back.");
            await RequireNoLiveVoucherAsync(UpfrontBillKey(order.Id, order.UpfrontBillNo!), "bill");
            order.CancelUpfrontBill(_user.UserName);
            await StockLedger.InTransactionAsync(_uow, async () => { await _uow.SaveChangesAsync(); return order.Id; });
        }

        // ================================================================ matching

        public async Task<decimal> SettleAsync(int orderId)
        {
            Require(PurchaseInventoryPermissions.PostingManage);
            var gateway = Gateway;
            var order = await LoadOrderAsync(orderId, track: false);
            var payments = (await PaymentsAsync(orderId)).Where(p => p.Status == SupplierPaymentStatus.Recorded).Select(p => PaymentKey(p.Id)).ToList();
            var bills = BillKeys(order, await InvoicesAsync(orderId));
            if (payments.Count == 0 || bills.Count == 0) return 0;
            var partyId = await PartyAsync(order.SupplierId);
            try { return await gateway.SettleAsync(new SupplierSettleRequest(Module, partyId, payments, bills, DateTime.Today)); }
            catch (AccountingRejectedException ex) { throw new PiDomainException(ex.Message); }
        }
    }
}
