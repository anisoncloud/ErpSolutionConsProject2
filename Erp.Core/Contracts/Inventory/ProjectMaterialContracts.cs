namespace Erp.Core.Contracts.Inventory
{
    /// <summary>
    /// Which construction projects a material report covers. Purchases: direct purchases tagged with one of the projects or made
    /// into one of the stores, and goods receipts into one of the stores. Issues: issues tagged with one of the projects.
    /// Dates are inclusive; empty means no limit.
    /// </summary>
    public record ProjectMaterialFilter(IReadOnlyCollection<int> ProjectIds, IReadOnlyCollection<int> WarehouseIds, DateTime? From = null, DateTime? To = null);

    /// <summary>
    /// One purchase line. <see cref="ProjectId"/>: the direct purchase's or purchase order's project; for a receipt, empty (its
    /// store's project). <see cref="Received"/>: purchase order lines only, the quantity received so far.
    /// </summary>
    public record MaterialPurchaseLine(DateTime Date, string Source, int DocumentId, string Number, int? ProjectId, int WarehouseId, string Seller,
        bool HasSupplier, int ProductId, string ProductCode, string ProductName, string? Unit, bool IsStocked, decimal Quantity, decimal Rate,
        decimal Amount, decimal? Trucks, string? VehicleNo, string? ChallanNo, decimal? Received = null);

    /// <summary>One posted stock issue line, valued at the average cost of the day it was issued.</summary>
    public record MaterialIssueLine(DateTime Date, int IssueId, string Number, int? ProjectId, string? WorkArea, string IssuedTo,
        int ProductId, string ProductCode, string ProductName, string? Unit, decimal Quantity, decimal Value);

    /// <summary>A store's movement of one product over a period. Other = adjustments, sales and corrections.</summary>
    public record MaterialBalanceRow(int ProductId, string ProductCode, string ProductName, string? Unit, decimal Opening, decimal Received,
        decimal Issued, decimal Other, decimal Closing, decimal ClosingValue);

    /// <summary>A payment to the supplier on a purchase order.</summary>
    public record OrderPaymentLine(DateTime Date, int PaymentId, string Number, decimal Amount, string? Reference);

    /// <summary>
    /// A purchase order for a project with money paid on it. <see cref="Paid"/> and <see cref="Received"/> (value of the posted
    /// goods receipts, any store) are as of the filter's end. Paid ahead = paid − received when more was paid. Project
    /// spending counts the order itself (<see cref="IProjectMaterialReport.BoughtLinesAsync"/>), not these payments. <see cref="AheadAtStart"/>: paid ahead the day before the filter's start (0 without a start).
    /// </summary>
    public record OrderPaidAheadRow(int OrderId, string Number, int ProjectId, string Supplier, DateTime OrderDate, string Status,
        decimal OrderTotal, decimal Paid, decimal Received, decimal AheadAtStart, IReadOnlyList<OrderPaymentLine> Payments)
    {
        public decimal AheadAtEnd => Math.Max(0, Paid - Received);
        /// <summary>How much more is paid ahead at the period's end than at its start.</summary>
        public decimal AheadChange => AheadAtEnd - AheadAtStart;
        public decimal StillToReceive => Math.Max(0, OrderTotal - Received);
    }

    /// <summary>Purchase &amp; Inventory's figures for construction projects (implemented in Purchase &amp; Inventory).</summary>
    public interface IProjectMaterialReport
    {
        /// <summary>Posted (not reversed) direct purchase and goods receipt lines, oldest first.</summary>
        Task<IReadOnlyList<MaterialPurchaseLine>> PurchaseLinesAsync(ProjectMaterialFilter filter);
        /// <summary>
        /// What was bought, counted when it is ordered: the projects' purchase orders (approved or later, by order date, at the
        /// ordered quantity; an order closed short at the received quantity), posted direct purchases, and posted receipts into the
        /// stores on orders that have no project. Receipts of an order with a project are left out: the order counts already.
        /// </summary>
        Task<IReadOnlyList<MaterialPurchaseLine>> BoughtLinesAsync(ProjectMaterialFilter filter);
        /// <summary>Posted (not reversed) issue lines, oldest first.</summary>
        Task<IReadOnlyList<MaterialIssueLine>> IssueLinesAsync(ProjectMaterialFilter filter);
        /// <summary>Opening, received, issued, other and closing per product of one store, from its movement ledger.</summary>
        Task<IReadOnlyList<MaterialBalanceRow>> BalanceAsync(int warehouseId, DateTime from, DateTime to);
        /// <summary>Purchase orders of the projects with a payment recorded up to the filter's end (cancelled payments left out).</summary>
        Task<IReadOnlyList<OrderPaidAheadRow>> OrdersPaidAheadAsync(ProjectMaterialFilter filter);
    }
}
