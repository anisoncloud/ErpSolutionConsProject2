using Erp.Core.Contracts.Inventory;
using Erp.Modules.Construction.Enums;

namespace Erp.Modules.Construction.DTOs
{
    /// <summary>One material bought: how much, for how much, and at which rates.</summary>
    public class MaterialPurchaseSummaryRow
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Unit { get; set; }
        public bool IsStocked { get; set; }
        public decimal Quantity { get; set; }
        public decimal Amount { get; set; }
        /// <summary>Amount ÷ quantity (weighted).</summary>
        public decimal AverageRate => Quantity == 0 ? 0 : Math.Round(Amount / Quantity, 2, MidpointRounding.AwayFromZero);
        public decimal MinRate { get; set; }
        public decimal MaxRate { get; set; }
        public decimal Trucks { get; set; }
        public decimal FromSuppliers { get; set; }
        /// <summary>Bought from shops for cash, with no supplier record.</summary>
        public decimal FromShops { get; set; }
        public int Purchases { get; set; }
    }

    public class MaterialPurchaseReport
    {
        public List<MaterialPurchaseSummaryRow> Summary { get; set; } = new();
        public List<MaterialPurchaseLine> Lines { get; set; } = new();
    }

    public class MaterialConsumptionRow
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string? Unit { get; set; }
        public decimal Quantity { get; set; }
        public decimal Value { get; set; }
        /// <summary>Bought for the same projects in the same period, to compare with what was used.</summary>
        public decimal Bought { get; set; }
    }

    public class MaterialConsumptionReport
    {
        public List<MaterialConsumptionRow> Summary { get; set; } = new();
        public List<MaterialIssueLine> Lines { get; set; } = new();
    }

    public class CostLine
    {
        public string Name { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    /// <summary>
    /// What a project has cost: materials used (issued at average cost), items bought that are not stocked, site expenses,
    /// contractor bills and salaries, all posted. Materials still in the site store are not a cost yet.
    /// </summary>
    public class ProjectCostDto
    {
        public int ProjectId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public ProjectStatus Status { get; set; }
        public bool IsActive { get; set; }
        public decimal Budget { get; set; }
        public decimal MaterialConsumed { get; set; }
        public decimal NotStocked { get; set; }
        public decimal SiteExpenses { get; set; }
        public decimal ContractorBills { get; set; }
        public decimal Salaries { get; set; }
        public decimal Total => MaterialConsumed + NotStocked + SiteExpenses + ContractorBills + Salaries;
        /// <summary>
        /// Money spent: every material bought, counted in full when it is ordered (used, in the store or still to come), instead of
        /// only what was used, and staff as paid (salaries net of advance cuts, plus advances when given), so an advance cut from a
        /// later salary is counted once.
        /// </summary>
        public decimal TotalSpent => MaterialsOrdered + NotStockedOrdered + SiteExpenses + ContractorBills + StaffPaid;
        /// <summary>Stocked materials bought, counted when ordered (<see cref="IProjectMaterialReport.BoughtLinesAsync"/>).</summary>
        public decimal MaterialsOrdered { get; set; }
        /// <summary>Items that are not stocked, counted when ordered.</summary>
        public decimal NotStockedOrdered { get; set; }
        /// <summary>Paid ahead at the end of the period: goods paid for, still to come.</summary>
        public decimal PaidAheadNow { get; set; }
        /// <summary>Net salary paid on the project's posted sheets (gross − advance cut − other cuts), by the month they are for.</summary>
        public decimal SalariesPaid { get; set; }
        /// <summary>Posted staff advances given on the project in the period.</summary>
        public decimal AdvancesPaid { get; set; }
        public decimal StaffPaid => SalariesPaid + AdvancesPaid;
        public decimal? BudgetUsedPercent => Budget > 0 ? Math.Round(Total * 100 / Budget, 1, MidpointRounding.AwayFromZero) : null;
        public decimal? BudgetLeft => Budget > 0 ? Budget - Total : null;
        /// <summary>Stocked materials received for the project (into its store or tagged with it).</summary>
        public decimal MaterialsBought { get; set; }
        /// <summary>Value of what is in the site store now.</summary>
        public decimal MaterialsInStore { get; set; }
        /// <summary>Posted bills − posted payments on the project's work orders (negative: advances).</summary>
        public decimal OwedToContractors { get; set; }
        public List<CostLine> ExpensesByHead { get; set; } = new();
    }

    /// <summary>
    /// Everything spent on one project: materials bought (stocked and not), site expenses by head, contractor bills by
    /// contractor, and staff: net salary paid by month, advances, every payment and a total per person. Totals are those of
    /// <see cref="Cost"/>, so they match the project cost report.
    /// </summary>
    public class ProjectSpendingReport
    {
        public ProjectCostDto Cost { get; set; } = new();
        /// <summary>Each product's total quantity and amount bought, counted when ordered.</summary>
        public List<MaterialPurchaseSummaryRow> Materials { get; set; } = new();
        /// <summary>Every purchase behind <see cref="Materials"/>: order lines at the ordered quantity, direct purchases, other receipts.</summary>
        public List<MaterialPurchaseLine> Purchases { get; set; } = new();
        public List<CostLine> ContractorBills { get; set; } = new();
        /// <summary>Each work order with a bill or payment in the period, or something still owed.</summary>
        public List<ContractorWorkSummary> ContractorWork { get; set; } = new();
        /// <summary>Every bill and payment of the period, by date.</summary>
        public List<ContractorEntryLine> ContractorEntries { get; set; } = new();
        /// <summary>Net salary paid per month (the month the salary is for).</summary>
        public List<CostLine> Salaries { get; set; } = new();
        /// <summary>Every salary line and every advance, by date.</summary>
        public List<StaffPaymentLine> StaffPayments { get; set; } = new();
        /// <summary>Each person's salary, advances, cuts and total paid on the project.</summary>
        public List<StaffPersonSummary> Staff { get; set; } = new();
    }

    /// <summary>One posted contractor bill or payment.</summary>
    public class ContractorEntryLine
    {
        public DateTime Date { get; set; }
        /// <summary>A bill is a project cost; a payment only settles it.</summary>
        public bool IsBill { get; set; }
        public int DocumentId { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Contractor { get; set; } = string.Empty;
        public int WorkOrderId { get; set; }
        public string WorkOrderNumber { get; set; } = string.Empty;
        public string Work { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public string? Note { get; set; }
        public decimal Amount { get; set; }
    }

    public class ContractorWorkSummary
    {
        public int ContractorId { get; set; }
        public string Contractor { get; set; } = string.Empty;
        public int WorkOrderId { get; set; }
        public string WorkOrderNumber { get; set; } = string.Empty;
        public string Work { get; set; } = string.Empty;
        /// <summary>Zero when the work is paid as billed.</summary>
        public decimal Agreed { get; set; }
        public decimal Billed { get; set; }
        public decimal Paid { get; set; }
        /// <summary>Billed less paid as of now, whatever the period; negative when paid in advance.</summary>
        public decimal Owed { get; set; }
    }

    /// <summary>One payment to a staff member: a line of a posted salary sheet, or a posted advance.</summary>
    public class StaffPaymentLine
    {
        public DateTime Date { get; set; }
        public bool IsAdvance { get; set; }
        public int DocumentId { get; set; }
        public string Number { get; set; } = string.Empty;
        /// <summary>Salary lines: the month the salary is for.</summary>
        public string? Period { get; set; }
        public int? EmployeeId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Designation { get; set; }
        public decimal Salary { get; set; }
        public decimal AdvanceCut { get; set; }
        public decimal OtherCut { get; set; }
        /// <summary>Cash paid: the net salary, or the advance.</summary>
        public decimal Paid { get; set; }
        public string? Note { get; set; }
    }

    public class StaffPersonSummary
    {
        public int? EmployeeId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Designation { get; set; }
        public decimal Salary { get; set; }
        public decimal AdvancesPaid { get; set; }
        public decimal AdvanceCut { get; set; }
        public decimal OtherCut { get; set; }
        public decimal SalaryPaid { get; set; }
        public decimal TotalPaid => SalaryPaid + AdvancesPaid;
        /// <summary>Advance the person still owes now, on every project.</summary>
        public decimal AdvanceOwed { get; set; }
    }

    public class CostByMonthRow
    {
        public string Name { get; set; } = string.Empty;
        public Dictionary<string, decimal> Months { get; set; } = new();
        public decimal Total => Months.Values.Sum();
        /// <summary>A sub-line (an expense head under "Site expenses").</summary>
        public bool Detail { get; set; }
    }

    public class CostByMonthReport
    {
        /// <summary>yyyy-MM keys, in order.</summary>
        public List<string> Months { get; set; } = new();
        public List<CostByMonthRow> Rows { get; set; } = new();
        public decimal MonthTotal(string month) => Rows.Where(r => !r.Detail).Sum(r => r.Months.GetValueOrDefault(month));
    }
}
