using Erp.Modules.PurchaseInventory.Enums;

namespace Erp.Modules.PurchaseInventory.DTOs
{
    // ---------------------------------------------------------------- requisitions

    public class RequisitionListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Department { get; set; }
        public string? RequestedBy { get; set; }
        public RequisitionStatus Status { get; set; }
        public DateTime NeededBy { get; set; }
        public int LineCount { get; set; }
    }

    public class RequisitionEditDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Department { get; set; }
        public string? Purpose { get; set; }
        public DateTime NeededBy { get; set; } = DateTime.Today.AddDays(14);
        public List<RequisitionLineEditDto> Lines { get; set; } = new();
        public string? RejectionReason { get; set; }
    }

    public class RequisitionLineEditDto
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; } = 1;
        public string? Note { get; set; }
    }

    public class RequisitionDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Department { get; set; }
        public string? Purpose { get; set; }
        public string? RequestedBy { get; set; }
        public DateTime NeededBy { get; set; }
        public RequisitionStatus Status { get; set; }
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public string? RejectionReason { get; set; }
        public string? CancelReason { get; set; }
        public List<RequisitionLineViewDto> Lines { get; set; } = new();
        public List<OrderRefDto> Orders { get; set; } = new();
    }

    public class RequisitionLineViewDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public decimal Quantity { get; set; }
        public decimal OrderedQuantity { get; set; }
        public string? Note { get; set; }
    }

    public record OrderRefDto(int Id, string Number, PurchaseOrderStatus Status, string SupplierName);

    // ---------------------------------------------------------------------- orders

    public class OrderListItemDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public int SupplierId { get; set; }
        public string SupplierName { get; set; } = string.Empty;
        public PurchaseOrderStatus Status { get; set; }
        public DateTime OrderDate { get; set; }
        public DateTime ExpectedDate { get; set; }
        public decimal Total { get; set; }
        public decimal OrderedQuantity { get; set; }
        public decimal ReceivedQuantity { get; set; }
        public bool IsOverdue { get; set; }
        public decimal ReceivedPercent => OrderedQuantity == 0 ? 0 : Math.Round(ReceivedQuantity / OrderedQuantity * 100, 0);
    }

    public class OrderEditDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public int SupplierId { get; set; }
        /// <summary>Today, or an earlier date for an order entered later.</summary>
        public DateTime OrderDate { get; set; } = DateTime.Today;
        public DateTime ExpectedDate { get; set; } = DateTime.Today.AddDays(7);
        public int PaymentTermsDays { get; set; }
        public string? DeliveryAddress { get; set; }
        public string? Notes { get; set; }
        public string? RejectionReason { get; set; }
        public int? RequisitionId { get; set; }
        /// <summary>Optional construction project the goods are for.</summary>
        public int? ProjectId { get; set; }
        /// <summary>The agreed advance; empty or zero when there is none.</summary>
        public decimal? AdvanceAmount { get; set; }
        public DateTime? AdvanceDueDate { get; set; }
        public List<OrderLineEditDto> Lines { get; set; } = new();
    }

    public class OrderLineEditDto
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; } = 1;
        public decimal UnitPrice { get; set; }
        public int? RequisitionLineId { get; set; }
    }

    public class OrderDetailsDto
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public int SupplierId { get; set; }
        public string SupplierName { get; set; } = string.Empty;
        public string? SupplierPhone { get; set; }
        public string? SupplierEmail { get; set; }
        public PurchaseOrderStatus Status { get; set; }
        public DateTime OrderDate { get; set; }
        public DateTime ExpectedDate { get; set; }
        public int PaymentTermsDays { get; set; }
        public string? DeliveryAddress { get; set; }
        public string? Notes { get; set; }
        public int? ProjectId { get; set; }
        public string? ProjectLabel { get; set; }
        public decimal Total { get; set; }
        public decimal AdvanceAmount { get; set; }
        public DateTime? AdvanceDueDate { get; set; }
        public bool IsOverdue { get; set; }
        public string? CreatedBy { get; set; }
        public string? ApprovedBy { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime? SentAt { get; set; }
        public string? RejectionReason { get; set; }
        public string? CancelReason { get; set; }
        public string? CloseReason { get; set; }
        public int? RequisitionId { get; set; }
        public string? RequisitionNumber { get; set; }
        public int? RfqId { get; set; }
        public string? RfqNumber { get; set; }
        public List<OrderLineViewDto> Lines { get; set; } = new();
        public List<ReceiptRefDto> Receipts { get; set; } = new();
    }

    public class OrderLineViewDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? UnitCode { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal Total { get; set; }
        public decimal ReceivedQuantity { get; set; }
        public decimal OpenQuantity { get; set; }
    }

    public enum OrderFilter { All = 0, Open = 1, Overdue = 2 }
}
