using Erp.Core;
using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.Entities
{
    public record RequisitionLineInput(int ProductId, decimal Quantity, string? Note);

    /// <summary><paramref name="RequisitionLineId"/> links an order line to the requisition line it satisfies (kept from creation; not changed later).</summary>
    public record OrderLineInput(int ProductId, decimal Quantity, decimal UnitPrice, int? RequisitionLineId = null);

    internal static class Rules
    {
        /// <summary>Maker-checker: the person who prepared a document cannot approve it, unless they hold the self-approval permission.</summary>
        public static void CheckApprover(string? createdBy, string? approver, bool canSelfApprove)
        {
            if (string.IsNullOrWhiteSpace(approver)) throw new PiDomainException("The approver is not known.");
            if (!canSelfApprove && string.Equals(createdBy, approver, StringComparison.OrdinalIgnoreCase))
                throw new PiDomainException("You prepared this document, so someone else must approve it.");
        }

        public static string Reason(string? reason, string what, int max = 300)
        {
            var r = (reason ?? "").Trim();
            if (r.Length < 3) throw new PiDomainException($"A reason is required to {what}.");
            if (r.Length > max) throw new PiDomainException($"The reason can be up to {max} characters.");
            return r;
        }
    }

    /// <summary>
    /// An internal request to buy things: draft, submitted, approved by someone else, then turned into purchase orders.
    /// Each line tracks how much has already been put on orders.
    /// </summary>
    public class PurchaseRequisition : BaseEntity
    {
        private readonly List<RequisitionLine> _lines = new();

        private PurchaseRequisition() { }

        public string Number { get; private set; } = string.Empty;
        public string Title { get; private set; } = string.Empty;
        public string? Department { get; private set; }
        public string? Purpose { get; private set; }
        public DateTime NeededBy { get; private set; }
        public RequisitionStatus Status { get; private set; } = RequisitionStatus.Draft;
        public DateTime? SubmittedAt { get; private set; }
        public string? ApprovedBy { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        /// <summary>Why the approver sent it back. Cleared on the next submit.</summary>
        public string? RejectionReason { get; private set; }
        public string? CancelReason { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<RequisitionLine> Lines => _lines;

        public static PurchaseRequisition Create(string number, string title, string? department, string? purpose, DateTime neededBy, DateTime today, string? by)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The requisition number is required.");
            var pr = new PurchaseRequisition { Number = number, CreatedBy = by };
            pr.SetHeader(title, department, purpose, neededBy, today, by, creating: true);
            return pr;
        }

        private void RequireDraft()
        {
            if (Status != RequisitionStatus.Draft) throw new PiDomainException("Only a draft requisition can be changed.");
        }

        public void SetHeader(string title, string? department, string? purpose, DateTime neededBy, DateTime today, string? by, bool creating = false)
        {
            if (!creating) RequireDraft();
            var t = (title ?? "").Trim();
            if (t.Length == 0 || t.Length > 150) throw new PiDomainException("The title is required (up to 150 characters).");
            if (department?.Length > 100) throw new PiDomainException("The department can be up to 100 characters.");
            if (purpose?.Length > 500) throw new PiDomainException("The purpose can be up to 500 characters.");
            if (neededBy.Date < today.Date) throw new PiDomainException("The needed-by date cannot be in the past.");
            Title = t;
            Department = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
            Purpose = string.IsNullOrWhiteSpace(purpose) ? null : purpose.Trim();
            NeededBy = neededBy.Date;
            Touch(by);
        }

        public void SetLines(IEnumerable<RequisitionLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new PiDomainException("Add at least one product.");
            if (list.Select(l => l.ProductId).Distinct().Count() != list.Count) throw new PiDomainException("A product can appear only once on a requisition.");
            foreach (var l in list)
            {
                if (l.ProductId <= 0) throw new PiDomainException("Choose a product on every line.");
                if (l.Quantity <= 0) throw new PiDomainException("Every quantity must be greater than zero.");
                if (l.Note?.Length > 300) throw new PiDomainException("A note can be up to 300 characters.");
            }
            foreach (var gone in _lines.Where(e => list.All(l => l.ProductId != e.ProductId)).ToList()) _lines.Remove(gone);
            foreach (var l in list)
            {
                var note = string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim();
                var existing = _lines.FirstOrDefault(e => e.ProductId == l.ProductId);
                if (existing is null) _lines.Add(new RequisitionLine { ProductId = l.ProductId, Quantity = l.Quantity, Note = note, CreatedBy = by });
                else { existing.Quantity = l.Quantity; existing.Note = note; }
            }
            Touch(by);
        }

        public void Submit(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new PiDomainException("Add at least one product before submitting.");
            Status = RequisitionStatus.Submitted;
            SubmittedAt = now;
            RejectionReason = null;
            Touch(by);
        }

        public void Approve(string? by, bool canSelfApprove, DateTime now)
        {
            if (Status != RequisitionStatus.Submitted) throw new PiDomainException("Only a submitted requisition can be approved.");
            Rules.CheckApprover(CreatedBy, by, canSelfApprove);
            Status = RequisitionStatus.Approved;
            ApprovedBy = by;
            ApprovedAt = now;
            Touch(by);
        }

        /// <summary>Sends it back to the requester as a draft, with the reason.</summary>
        public void Reject(string reason, string? by)
        {
            if (Status != RequisitionStatus.Submitted) throw new PiDomainException("Only a submitted requisition can be sent back.");
            RejectionReason = Rules.Reason(reason, "send it back");
            Status = RequisitionStatus.Draft;
            SubmittedAt = null;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (Status is RequisitionStatus.Cancelled or RequisitionStatus.Ordered) throw new PiDomainException("This requisition can no longer be cancelled.");
            if (_lines.Any(l => l.OrderedQuantity > 0)) throw new PiDomainException("Part of this requisition is already on a purchase order. Cancel those orders first.");
            CancelReason = Rules.Reason(reason, "cancel");
            Status = RequisitionStatus.Cancelled;
            Touch(by);
        }

        // ------------------------------------------------ used when orders are made or cancelled

        /// <summary>Puts quantity of a line on an order. The requisition must be approved and the quantity must still be open.</summary>
        public void RegisterOrdered(int lineId, decimal quantity)
        {
            if (Status is not (RequisitionStatus.Approved or RequisitionStatus.Ordered)) throw new PiDomainException("Only an approved requisition can be ordered.");
            var line = _lines.FirstOrDefault(l => l.Id == lineId) ?? throw new PiDomainException("The requisition line was not found.");
            if (quantity <= 0) throw new PiDomainException("The ordered quantity must be greater than zero.");
            if (quantity > line.RemainingQuantity) throw new PiDomainException($"Only {line.RemainingQuantity:N2} of this product is still open on {Number}.");
            line.OrderedQuantity += quantity;
            Settle();
        }

        public void ReleaseOrdered(int lineId, decimal quantity)
        {
            var line = _lines.FirstOrDefault(l => l.Id == lineId) ?? throw new PiDomainException("The requisition line was not found.");
            if (quantity <= 0 || quantity > line.OrderedQuantity) throw new PiDomainException("The quantity to release is not valid.");
            line.OrderedQuantity -= quantity;
            Settle();
        }

        private void Settle()
        {
            if (Status is RequisitionStatus.Approved or RequisitionStatus.Ordered)
                Status = _lines.All(l => l.RemainingQuantity <= 0) ? RequisitionStatus.Ordered : RequisitionStatus.Approved;
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class RequisitionLine : BaseEntity
    {
        public int RequisitionId { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public string? Note { get; set; }
        /// <summary>How much is on purchase orders. Changed only through the requisition's methods.</summary>
        public decimal OrderedQuantity { get; internal set; }
        public decimal RemainingQuantity => Quantity - OrderedQuantity;
    }

    /// <summary>
    /// A purchase order to one supplier. Draft, submitted, approved by someone else, sent, then received (fully or in part)
    /// as goods arrive. Receipts are registered by the goods receiving process (slice 4) through <see cref="RegisterReceipt"/>.
    /// </summary>
    public class PurchaseOrder : BaseEntity
    {
        private readonly List<PurchaseOrderLine> _lines = new();

        private PurchaseOrder() { }

        public string Number { get; private set; } = string.Empty;
        public int SupplierId { get; private set; }
        public DateTime OrderDate { get; private set; }
        public DateTime ExpectedDate { get; private set; }
        public int PaymentTermsDays { get; private set; }
        public string? DeliveryAddress { get; private set; }
        public string? Notes { get; private set; }
        public PurchaseOrderStatus Status { get; private set; } = PurchaseOrderStatus.Draft;
        public int? RequisitionId { get; private set; }
        public int? RfqId { get; private set; }
        public int? QuotationId { get; private set; }
        public DateTime? SubmittedAt { get; private set; }
        public string? ApprovedBy { get; private set; }
        public DateTime? ApprovedAt { get; private set; }
        public string? RejectionReason { get; private set; }
        public DateTime? SentAt { get; private set; }
        public string? CancelReason { get; private set; }
        public string? CloseReason { get; private set; }
        /// <summary>
        /// The supplier's bill for the whole order, entered before the goods come (paid in full, delivered in installments). Then the
        /// order is billed once: receipts clear "goods paid for, not received" and no invoice is entered per receipt.
        /// </summary>
        public string? UpfrontBillNo { get; private set; }
        public DateTime? UpfrontBillDate { get; private set; }
        public int? UpfrontVatCodeId { get; private set; }
        public string? UpfrontBilledBy { get; private set; }
        /// <summary>
        /// The construction project the goods are for (soft link), so that money paid in advance counts as the project's spending
        /// before the goods arrive. Receipts default to the project's site store.
        /// </summary>
        public int? ProjectId { get; private set; }
        /// <summary>The advance agreed with the supplier (zero when none). A plan only: the money is a <see cref="SupplierPayment"/>, after approval.</summary>
        public decimal AdvanceAmount { get; private set; }
        /// <summary>The day the advance is to be paid by; null when no date was agreed.</summary>
        public DateTime? AdvanceDueDate { get; private set; }
        public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
        public IReadOnlyCollection<PurchaseOrderLine> Lines => _lines;

        public decimal Total => _lines.Sum(l => l.Total);
        public bool IsBilledUpfront => UpfrontBillNo != null;

        /// <summary>
        /// Bills the whole order now. Only an approved or sent order with nothing received yet; the caller checks that no invoice exists.
        /// </summary>
        public void BillUpfront(string billNo, DateTime billDate, int? vatCodeId, DateTime today, string? by)
        {
            if (Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent))
                throw new PiDomainException("Only an approved order with nothing received yet can be billed in full.");
            if (IsBilledUpfront) throw new PiDomainException("This order is already billed in full.");
            if (_lines.Any(l => l.ReceivedQuantity > 0)) throw new PiDomainException("Goods were already received on this order: bill each receipt instead.");
            var no = (billNo ?? "").Trim();
            if (no.Length is 0 or > 50) throw new PiDomainException("Enter the supplier's bill number (up to 50 characters).");
            if (billDate.Date > today.Date) throw new PiDomainException("The bill date cannot be in the future.");
            UpfrontBillNo = no;
            UpfrontBillDate = billDate.Date;
            UpfrontVatCodeId = vatCodeId is > 0 ? vatCodeId : null;
            UpfrontBilledBy = by;
            Touch(by);
        }

        /// <summary>The agreed advance, set while the order is a draft. It may be above the total, which is before tax.</summary>
        public void SetAdvance(decimal amount, DateTime? dueDate, string? by)
        {
            RequireDraft();
            if (amount < 0) throw new PiDomainException("The advance cannot be negative.");
            var value = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            if (value > 0 && dueDate is DateTime due && due.Date < OrderDate) throw new PiDomainException("The advance cannot be due before the order date.");
            AdvanceAmount = value;
            AdvanceDueDate = value > 0 ? dueDate?.Date : null;
            Touch(by);
        }

        /// <summary>Links the order to a construction project (or none). Not on a closed or cancelled order. The caller checks the project.</summary>
        public void SetProject(int? projectId, string? by)
        {
            if (Status is PurchaseOrderStatus.Closed or PurchaseOrderStatus.Cancelled) throw new PiDomainException("A closed or cancelled order cannot change its project.");
            var value = projectId is > 0 ? projectId : null;
            if (value == ProjectId) return;
            ProjectId = value;
            Touch(by);
        }

        /// <summary>Takes the upfront bill back, while nothing was received. The caller checks Accounting holds no live voucher for it.</summary>
        public void CancelUpfrontBill(string? by)
        {
            if (!IsBilledUpfront) throw new PiDomainException("This order has no bill for the whole order.");
            if (_lines.Any(l => l.ReceivedQuantity > 0)) throw new PiDomainException("Goods were already received against the bill; it can no longer be taken back.");
            UpfrontBillNo = null;
            UpfrontBillDate = null;
            UpfrontVatCodeId = null;
            UpfrontBilledBy = null;
            Touch(by);
        }

        public static PurchaseOrder Create(string number, int supplierId, DateTime expectedDate, int paymentTermsDays, string? deliveryAddress, string? notes,
            DateTime today, string? by, int? requisitionId = null, int? rfqId = null, int? quotationId = null, DateTime? orderDate = null)
        {
            if (string.IsNullOrWhiteSpace(number)) throw new PiDomainException("The order number is required.");
            var po = new PurchaseOrder
            {
                Number = number, OrderDate = today.Date, CreatedBy = by,
                RequisitionId = requisitionId, RfqId = rfqId, QuotationId = quotationId
            };
            po.SetHeader(supplierId, expectedDate, paymentTermsDays, deliveryAddress, notes, today, by, creating: true, orderDate: orderDate);
            return po;
        }

        private void RequireDraft()
        {
            if (Status != PurchaseOrderStatus.Draft) throw new PiDomainException("Only a draft order can be changed.");
        }

        /// <summary>The order date may be in the past (an order entered later), never in the future. Null keeps the date it has.</summary>
        public void SetHeader(int supplierId, DateTime expectedDate, int paymentTermsDays, string? deliveryAddress, string? notes, DateTime today, string? by,
            bool creating = false, DateTime? orderDate = null)
        {
            if (!creating) RequireDraft();
            if (supplierId <= 0) throw new PiDomainException("Choose a supplier.");
            var ordered = (orderDate ?? OrderDate).Date;
            if (ordered > today.Date) throw new PiDomainException("The order date cannot be in the future.");
            if (expectedDate.Date < ordered) throw new PiDomainException("The expected delivery date cannot be before the order date.");
            if (paymentTermsDays is < 0 or > 365) throw new PiDomainException("Payment terms must be between 0 and 365 days.");
            if (deliveryAddress?.Length > 300) throw new PiDomainException("The delivery address can be up to 300 characters.");
            if (notes?.Length > 1000) throw new PiDomainException("The notes can be up to 1000 characters.");
            SupplierId = supplierId;
            OrderDate = ordered;
            ExpectedDate = expectedDate.Date;
            PaymentTermsDays = paymentTermsDays;
            DeliveryAddress = string.IsNullOrWhiteSpace(deliveryAddress) ? null : deliveryAddress.Trim();
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            Touch(by);
        }

        public void SetLines(IEnumerable<OrderLineInput> lines, string? by)
        {
            RequireDraft();
            var list = lines.ToList();
            if (list.Count == 0) throw new PiDomainException("Add at least one product to the order.");
            if (list.Select(l => l.ProductId).Distinct().Count() != list.Count) throw new PiDomainException("A product can appear only once on an order.");
            foreach (var l in list)
            {
                if (l.ProductId <= 0) throw new PiDomainException("Choose a product on every line.");
                if (l.Quantity <= 0) throw new PiDomainException("Every quantity must be greater than zero.");
                if (l.UnitPrice <= 0) throw new PiDomainException("Every price must be greater than zero.");
            }
            foreach (var gone in _lines.Where(e => list.All(l => l.ProductId != e.ProductId)).ToList()) _lines.Remove(gone);
            foreach (var l in list)
            {
                var existing = _lines.FirstOrDefault(e => e.ProductId == l.ProductId);
                if (existing is null) _lines.Add(new PurchaseOrderLine { ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, RequisitionLineId = l.RequisitionLineId, CreatedBy = by });
                else { existing.Quantity = l.Quantity; existing.UnitPrice = l.UnitPrice; }
            }
            Touch(by);
        }

        public void Submit(string? by, DateTime now)
        {
            RequireDraft();
            if (_lines.Count == 0) throw new PiDomainException("Add at least one product before submitting.");
            Status = PurchaseOrderStatus.Submitted;
            SubmittedAt = now;
            RejectionReason = null;
            Touch(by);
        }

        public void Approve(string? by, bool canSelfApprove, DateTime now)
        {
            if (Status != PurchaseOrderStatus.Submitted) throw new PiDomainException("Only a submitted order can be approved.");
            Rules.CheckApprover(CreatedBy, by, canSelfApprove);
            Status = PurchaseOrderStatus.Approved;
            ApprovedBy = by;
            ApprovedAt = now;
            Touch(by);
        }

        public void Reject(string reason, string? by)
        {
            if (Status != PurchaseOrderStatus.Submitted) throw new PiDomainException("Only a submitted order can be sent back.");
            RejectionReason = Rules.Reason(reason, "send it back");
            Status = PurchaseOrderStatus.Draft;
            SubmittedAt = null;
            Touch(by);
        }

        /// <summary>Records that the order was handed to the supplier.</summary>
        public void MarkSent(DateTime today, string? by)
        {
            if (Status != PurchaseOrderStatus.Approved) throw new PiDomainException("Only an approved order can be marked as sent.");
            Status = PurchaseOrderStatus.Sent;
            SentAt = today;
            Touch(by);
        }

        public void Cancel(string reason, string? by)
        {
            if (Status is PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received or PurchaseOrderStatus.Closed or PurchaseOrderStatus.Cancelled)
                throw new PiDomainException("This order can no longer be cancelled.");
            CancelReason = Rules.Reason(reason, "cancel");
            Status = PurchaseOrderStatus.Cancelled;
            Touch(by);
        }

        /// <summary>Ends a partly received order: the rest will not come.</summary>
        public void Close(string reason, string? by)
        {
            if (Status != PurchaseOrderStatus.PartiallyReceived) throw new PiDomainException("Only a partly received order can be closed short.");
            CloseReason = Rules.Reason(reason, "close the order");
            Status = PurchaseOrderStatus.Closed;
            Touch(by);
        }

        // ---------------------------------------------------------------- receiving

        public bool IsOpenForReceiving => Status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived;

        public bool IsOverdue(DateTime today) => IsOpenForReceiving && ExpectedDate.Date < today.Date;

        public void RegisterReceipt(int lineId, decimal quantity)
        {
            if (!IsOpenForReceiving) throw new PiDomainException("This order is not open for receiving.");
            var line = _lines.FirstOrDefault(l => l.Id == lineId) ?? throw new PiDomainException("The order line was not found.");
            if (quantity <= 0) throw new PiDomainException("The received quantity must be greater than zero.");
            if (quantity > line.OpenQuantity) throw new PiDomainException($"Only {line.OpenQuantity:N2} of this product is still expected on {Number}.");
            line.ReceivedQuantity += quantity;
            UpdatedAt = DateTime.UtcNow;   // the order row must change so its row version guards against two receipts at once
            Settle();
        }

        /// <summary>Takes back a receipt (a returned or cancelled receipt).</summary>
        public void ReverseReceipt(int lineId, decimal quantity)
        {
            var line = _lines.FirstOrDefault(l => l.Id == lineId) ?? throw new PiDomainException("The order line was not found.");
            if (quantity <= 0 || quantity > line.ReceivedQuantity) throw new PiDomainException("The quantity to reverse is not valid.");
            if (Status is PurchaseOrderStatus.Closed or PurchaseOrderStatus.Cancelled or PurchaseOrderStatus.Draft or PurchaseOrderStatus.Submitted)
                throw new PiDomainException("This order does not accept receipt changes.");
            line.ReceivedQuantity -= quantity;
            UpdatedAt = DateTime.UtcNow;
            Settle();
        }

        private void Settle()
        {
            if (Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Sent or PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received)) return;
            var received = _lines.Sum(l => l.ReceivedQuantity);
            Status = _lines.All(l => l.OpenQuantity <= 0) ? PurchaseOrderStatus.Received
                   : received > 0 ? PurchaseOrderStatus.PartiallyReceived
                   : SentAt is null ? PurchaseOrderStatus.Approved : PurchaseOrderStatus.Sent;
        }

        private void Touch(string? by) { UpdatedBy = by; UpdatedAt = DateTime.UtcNow; }
    }

    public class PurchaseOrderLine : BaseEntity
    {
        public int OrderId { get; set; }
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public int? RequisitionLineId { get; set; }
        public decimal ReceivedQuantity { get; internal set; }
        public decimal OpenQuantity => Quantity - ReceivedQuantity;
        public decimal Total => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
        public decimal ReceivedValue => Math.Round(ReceivedQuantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
    }
}
