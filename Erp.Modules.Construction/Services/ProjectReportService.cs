using Erp.Core.Contracts.Inventory;
using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Construction.Services
{
    /// <summary>
    /// Construction's reports. Material figures come from Purchase &amp; Inventory through <see cref="IProjectMaterialReport"/>
    /// (without it they are empty); expenses, contractor bills and salaries from Construction itself. Only posted documents count.
    /// </summary>
    public interface IProjectReportService
    {
        /// <summary>Every project's cost against its budget (inactive projects too).</summary>
        Task<List<ProjectCostDto>> ProjectCostsAsync(DateTime? from = null, DateTime? to = null);
        Task<ProjectCostDto?> ProjectCostAsync(int projectId, DateTime? from = null, DateTime? to = null);
        Task<MaterialPurchaseReport> MaterialPurchasesAsync(int? projectId, DateTime? from, DateTime? to, string? term = null);
        Task<MaterialConsumptionReport> MaterialConsumptionAsync(int? projectId, DateTime? from, DateTime? to, string? term = null);
        /// <summary>The project's site store: opening, received, issued, other, closing.</summary>
        Task<IReadOnlyList<MaterialBalanceRow>> MaterialBalanceAsync(int projectId, DateTime from, DateTime to);
        Task<CostByMonthReport> CostsByMonthAsync(int? projectId, DateTime from, DateTime to);
        /// <summary>Everything spent on one project, materials counted in full when ordered; null when there is no such project.</summary>
        Task<ProjectSpendingReport?> SpendingAsync(int projectId, DateTime? from, DateTime? to);
    }

    public class ProjectReportService : IProjectReportService
    {
        private readonly IConstructionUnitOfWork _uow;
        private readonly IProjectMaterialReport? _materials;

        public ProjectReportService(IConstructionUnitOfWork uow, IProjectMaterialReport? materials = null)
        {
            _uow = uow;
            _materials = materials;
        }

        private async Task<List<Project>> ProjectsAsync(int? projectId) =>
            await _uow.Projects.Query().AsNoTracking().Where(p => !p.IsDeleted && (projectId == null || p.Id == projectId)).OrderBy(p => p.Code).ToListAsync();

        private static ProjectMaterialFilter Filter(List<Project> projects, DateTime? from, DateTime? to) =>
            new(projects.Select(p => p.Id).ToList(), projects.Where(p => p.WarehouseId != null).Select(p => p.WarehouseId!.Value).ToList(), from, to);

        /// <summary>A purchase line's project: its own, else its store's.</summary>
        private static int? ProjectOf(MaterialPurchaseLine l, List<Project> projects) =>
            l.ProjectId ?? projects.FirstOrDefault(p => p.WarehouseId == l.WarehouseId)?.Id;

        private static bool Matches(string? term, string code, string name) =>
            string.IsNullOrWhiteSpace(term) || code.Contains(term.Trim(), StringComparison.OrdinalIgnoreCase) || name.Contains(term.Trim(), StringComparison.OrdinalIgnoreCase);

        // ================================================================== materials

        public async Task<MaterialPurchaseReport> MaterialPurchasesAsync(int? projectId, DateTime? from, DateTime? to, string? term = null)
        {
            var projects = await ProjectsAsync(projectId);
            if (_materials is null || projects.Count == 0) return new MaterialPurchaseReport();
            var lines = (await _materials.PurchaseLinesAsync(Filter(projects, from, to))).Where(l => Matches(term, l.ProductCode, l.ProductName)).ToList();
            return new MaterialPurchaseReport { Lines = lines, Summary = Summarise(lines) };
        }

        private static List<MaterialPurchaseSummaryRow> Summarise(List<MaterialPurchaseLine> lines) =>
            lines.GroupBy(l => l.ProductId).Select(g => new MaterialPurchaseSummaryRow
            {
                ProductId = g.Key, ProductCode = g.First().ProductCode, ProductName = g.First().ProductName, Unit = g.First().Unit, IsStocked = g.First().IsStocked,
                Quantity = g.Sum(l => l.Quantity), Amount = g.Sum(l => l.Amount), MinRate = g.Min(l => l.Rate), MaxRate = g.Max(l => l.Rate),
                Trucks = g.Sum(l => l.Trucks ?? 0), FromSuppliers = g.Where(l => l.HasSupplier).Sum(l => l.Amount),
                FromShops = g.Where(l => !l.HasSupplier).Sum(l => l.Amount), Purchases = g.Select(l => (l.Source, l.DocumentId)).Distinct().Count()
            }).OrderBy(r => r.ProductCode).ToList();

        public async Task<MaterialConsumptionReport> MaterialConsumptionAsync(int? projectId, DateTime? from, DateTime? to, string? term = null)
        {
            var projects = await ProjectsAsync(projectId);
            if (_materials is null || projects.Count == 0) return new MaterialConsumptionReport();
            var filter = Filter(projects, from, to);
            var lines = (await _materials.IssueLinesAsync(filter)).Where(l => Matches(term, l.ProductCode, l.ProductName)).ToList();
            var bought = (await _materials.PurchaseLinesAsync(filter)).GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
            return new MaterialConsumptionReport
            {
                Lines = lines,
                Summary = lines.GroupBy(l => l.ProductId).Select(g => new MaterialConsumptionRow
                {
                    ProductId = g.Key, ProductCode = g.First().ProductCode, ProductName = g.First().ProductName, Unit = g.First().Unit,
                    Quantity = g.Sum(l => l.Quantity), Value = g.Sum(l => l.Value), Bought = bought.GetValueOrDefault(g.Key)
                }).OrderBy(r => r.ProductCode).ToList()
            };
        }

        public async Task<IReadOnlyList<MaterialBalanceRow>> MaterialBalanceAsync(int projectId, DateTime from, DateTime to)
        {
            var project = (await ProjectsAsync(projectId)).FirstOrDefault();
            if (_materials is null || project?.WarehouseId is not int store) return Array.Empty<MaterialBalanceRow>();
            return await _materials.BalanceAsync(store, from, to);
        }

        // ================================================================== costs

        public async Task<ProjectCostDto?> ProjectCostAsync(int projectId, DateTime? from = null, DateTime? to = null) =>
            (await CostsAsync(projectId, from, to)).FirstOrDefault();

        public Task<List<ProjectCostDto>> ProjectCostsAsync(DateTime? from = null, DateTime? to = null) => CostsAsync(null, from, to);

        private async Task<List<ProjectCostDto>> CostsAsync(int? projectId, DateTime? from, DateTime? to)
        {
            var projects = await ProjectsAsync(projectId);
            if (projects.Count == 0) return new();
            var ids = projects.Select(p => p.Id).ToList();
            var start = from?.Date ?? DateTime.MinValue;
            var end = to?.Date ?? DateTime.MaxValue.Date;

            List<MaterialPurchaseLine> purchases = new();
            List<MaterialPurchaseLine> bought = new();
            List<MaterialIssueLine> issues = new();
            List<OrderPaidAheadRow> paidOrders = new();
            var inStore = new Dictionary<int, decimal>();
            if (_materials is not null)
            {
                var filter = Filter(projects, from, to);
                purchases = (await _materials.PurchaseLinesAsync(filter)).ToList();
                bought = (await _materials.BoughtLinesAsync(filter)).ToList();
                issues = (await _materials.IssueLinesAsync(filter)).ToList();
                paidOrders = (await _materials.OrdersPaidAheadAsync(filter)).ToList();
                var asOf = to?.Date ?? DateTime.Today;   // the closing value counts every movement up to that day
                foreach (var p in projects.Where(p => p.WarehouseId != null))
                    inStore[p.Id] = (await _materials.BalanceAsync(p.WarehouseId!.Value, asOf, asOf)).Sum(r => r.ClosingValue);
            }

            var expenses = await _uow.SiteExpenses.Query().AsNoTracking().Include(e => e.Lines)
                .Where(e => !e.IsDeleted && e.Status == SiteExpenseStatus.Posted && ids.Contains(e.ProjectId) && e.ExpenseDate >= start && e.ExpenseDate <= end)
                .ToListAsync();
            var heads = await _uow.ExpenseHeads.Query().AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name);
            var workOrders = await _uow.ContractorWorkOrders.Query().AsNoTracking().Where(w => !w.IsDeleted && ids.Contains(w.ProjectId))
                .ToDictionaryAsync(w => w.Id, w => w.ProjectId);
            var woIds = workOrders.Keys.ToList();
            var contractor = await _uow.ContractorTransactions.Query().AsNoTracking()
                .Where(t => !t.IsDeleted && t.Status == ContractorTransactionStatus.Posted && woIds.Contains(t.WorkOrderId))
                .Select(t => new { t.WorkOrderId, t.Kind, t.Amount, t.TransactionDate }).ToListAsync();
            var sheets = await _uow.SalarySheets.Query().AsNoTracking().Include(s => s.Lines)
                .Where(s => !s.IsDeleted && s.Status == SalarySheetStatus.Posted && ids.Contains(s.ProjectId)).ToListAsync();
            sheets = sheets.Where(s => new DateTime(s.Year, s.Month, 1) >= new DateTime(start.Year, start.Month, 1) && new DateTime(s.Year, s.Month, 1) <= end).ToList();
            var advances = await _uow.StaffAdvances.Query().AsNoTracking()
                .Where(a => !a.IsDeleted && a.Status == SalarySheetStatus.Posted && ids.Contains(a.ProjectId) && a.AdvanceDate >= start && a.AdvanceDate <= end)
                .Select(a => new { a.ProjectId, a.Amount }).ToListAsync();

            return projects.Select(p =>
            {
                var mine = purchases.Where(l => ProjectOf(l, projects) == p.Id).ToList();
                var myBought = bought.Where(l => ProjectOf(l, projects) == p.Id).ToList();
                var myExpenses = expenses.Where(e => e.ProjectId == p.Id).SelectMany(e => e.Lines).ToList();
                var myContractor = contractor.Where(t => workOrders[t.WorkOrderId] == p.Id).ToList();
                return new ProjectCostDto
                {
                    ProjectId = p.Id, Code = p.Code, Name = p.Name, Status = p.Status, IsActive = p.IsActive, Budget = p.Budget,
                    MaterialConsumed = issues.Where(i => i.ProjectId == p.Id).Sum(i => i.Value),
                    NotStocked = mine.Where(l => !l.IsStocked).Sum(l => l.Amount),
                    MaterialsBought = mine.Where(l => l.IsStocked).Sum(l => l.Amount),
                    MaterialsOrdered = myBought.Where(l => l.IsStocked).Sum(l => l.Amount),
                    NotStockedOrdered = myBought.Where(l => !l.IsStocked).Sum(l => l.Amount),
                    PaidAheadNow = paidOrders.Where(o => o.ProjectId == p.Id).Sum(o => o.AheadAtEnd),
                    MaterialsInStore = inStore.GetValueOrDefault(p.Id),
                    SiteExpenses = myExpenses.Sum(l => l.Amount),
                    ExpensesByHead = myExpenses.GroupBy(l => l.ExpenseHeadId)
                        .Select(g => new CostLine { Name = heads.GetValueOrDefault(g.Key) ?? "?", Amount = g.Sum(l => l.Amount) })
                        .OrderByDescending(c => c.Amount).ToList(),
                    ContractorBills = myContractor.Where(t => t.Kind == ContractorTransactionKind.Bill && t.TransactionDate >= start && t.TransactionDate <= end).Sum(t => t.Amount),
                    // What is owed is as of now, whatever the period.
                    OwedToContractors = myContractor.Sum(t => t.Kind == ContractorTransactionKind.Bill ? t.Amount : -t.Amount),
                    Salaries = sheets.Where(s => s.ProjectId == p.Id).Sum(s => s.Gross - s.OtherDeducted),
                    SalariesPaid = sheets.Where(s => s.ProjectId == p.Id).Sum(s => s.Net),
                    AdvancesPaid = advances.Where(a => a.ProjectId == p.Id).Sum(a => a.Amount)
                };
            }).ToList();
        }

        public async Task<ProjectSpendingReport?> SpendingAsync(int projectId, DateTime? from, DateTime? to)
        {
            var cost = await ProjectCostAsync(projectId, from, to);
            if (cost is null) return null;
            var start = from?.Date ?? DateTime.MinValue;
            var end = to?.Date ?? DateTime.MaxValue.Date;

            // Same filters as CostsAsync, so the sections add up to its totals.
            var workOrders = await _uow.ContractorWorkOrders.Query().AsNoTracking().Where(w => !w.IsDeleted && w.ProjectId == projectId)
                .ToDictionaryAsync(w => w.Id);
            var woIds = workOrders.Keys.ToList();
            var contractorEntries = await _uow.ContractorTransactions.Query().AsNoTracking()
                .Where(t => !t.IsDeleted && t.Status == ContractorTransactionStatus.Posted && woIds.Contains(t.WorkOrderId))
                .OrderBy(t => t.TransactionDate).ThenBy(t => t.Id).ToListAsync();
            var inPeriod = contractorEntries.Where(t => t.TransactionDate >= start && t.TransactionDate <= end).ToList();
            var bills = inPeriod.Where(t => t.Kind == ContractorTransactionKind.Bill).ToList();
            var contractorIds = workOrders.Values.Select(w => w.ContractorId).Distinct().ToList();
            var contractors = await _uow.Contractors.Query().AsNoTracking().Where(c => contractorIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Code + " - " + c.Name);
            string ContractorOf(ContractorWorkOrder w) => contractors.GetValueOrDefault(w.ContractorId) ?? "?";
            static decimal Sum(IEnumerable<ContractorTransaction> entries, ContractorTransactionKind kind) => entries.Where(t => t.Kind == kind).Sum(t => t.Amount);
            var work = workOrders.Values.Select(w => new ContractorWorkSummary
            {
                ContractorId = w.ContractorId, Contractor = ContractorOf(w), WorkOrderId = w.Id, WorkOrderNumber = w.Number, Work = w.Description, Agreed = w.AgreedAmount,
                Billed = Sum(inPeriod.Where(t => t.WorkOrderId == w.Id), ContractorTransactionKind.Bill),
                Paid = Sum(inPeriod.Where(t => t.WorkOrderId == w.Id), ContractorTransactionKind.Payment),
                Owed = Sum(contractorEntries.Where(t => t.WorkOrderId == w.Id), ContractorTransactionKind.Bill)
                       - Sum(contractorEntries.Where(t => t.WorkOrderId == w.Id), ContractorTransactionKind.Payment)
            }).Where(w => w.Billed != 0 || w.Paid != 0 || w.Owed != 0).OrderBy(w => w.Contractor).ThenBy(w => w.WorkOrderNumber).ToList();

            var sheets = await _uow.SalarySheets.Query().AsNoTracking().Include(s => s.Lines)
                .Where(s => !s.IsDeleted && s.Status == SalarySheetStatus.Posted && s.ProjectId == projectId).ToListAsync();
            sheets = sheets.Where(s => new DateTime(s.Year, s.Month, 1) >= new DateTime(start.Year, start.Month, 1) && new DateTime(s.Year, s.Month, 1) <= end).ToList();
            var advances = await _uow.StaffAdvances.Query().AsNoTracking()
                .Where(a => !a.IsDeleted && a.Status == SalarySheetStatus.Posted && a.ProjectId == projectId && a.AdvanceDate >= start && a.AdvanceDate <= end)
                .ToListAsync();

            var payments = sheets.SelectMany(s => s.Lines.OrderBy(l => l.LineNo).Select(l => new StaffPaymentLine
                {
                    Date = s.PaymentDate, DocumentId = s.Id, Number = s.Number, Period = s.Period, EmployeeId = l.EmployeeId, Name = l.Name,
                    Designation = l.Designation, Salary = l.Gross, AdvanceCut = l.AdvanceDeduction, OtherCut = l.OtherDeduction, Paid = l.Net, Note = l.Remarks
                }))
                .Concat(advances.Select(a => new StaffPaymentLine
                {
                    Date = a.AdvanceDate, IsAdvance = true, DocumentId = a.Id, Number = a.Number, EmployeeId = a.EmployeeId, Name = a.Name, Paid = a.Amount, Note = a.Reason
                }))
                .OrderBy(p => p.Date).ThenBy(p => p.Number).ToList();
            var owed = await SalaryService.AdvanceBalancesAsync(_uow);
            var staff = payments.GroupBy(p => SalaryService.PersonKey(p.EmployeeId, p.Name)).Select(g => new StaffPersonSummary
            {
                EmployeeId = g.First().EmployeeId, Name = g.Last().Name, Designation = g.LastOrDefault(p => p.Designation != null)?.Designation,
                Salary = g.Sum(p => p.Salary), AdvancesPaid = g.Where(p => p.IsAdvance).Sum(p => p.Paid), AdvanceCut = g.Sum(p => p.AdvanceCut),
                OtherCut = g.Sum(p => p.OtherCut), SalaryPaid = g.Where(p => !p.IsAdvance).Sum(p => p.Paid),
                AdvanceOwed = owed.GetValueOrDefault(g.Key)?.Outstanding ?? 0
            }).OrderByDescending(s => s.TotalPaid).ThenBy(s => s.Name).ToList();

            var purchases = _materials is null ? new()
                : (await _materials.BoughtLinesAsync(Filter(await ProjectsAsync(projectId), from, to))).ToList();

            return new ProjectSpendingReport
            {
                Cost = cost,
                Materials = Summarise(purchases),
                Purchases = purchases,
                ContractorBills = bills.GroupBy(b => workOrders[b.WorkOrderId].ContractorId)
                    .Select(g => new CostLine { Name = contractors.GetValueOrDefault(g.Key) ?? "?", Amount = g.Sum(b => b.Amount) })
                    .OrderByDescending(c => c.Amount).ToList(),
                ContractorWork = work,
                ContractorEntries = inPeriod.Select(t => new ContractorEntryLine
                {
                    Date = t.TransactionDate, IsBill = t.Kind == ContractorTransactionKind.Bill, DocumentId = t.Id, Number = t.Number,
                    Contractor = ContractorOf(workOrders[t.WorkOrderId]), WorkOrderId = t.WorkOrderId, WorkOrderNumber = workOrders[t.WorkOrderId].Number,
                    Work = workOrders[t.WorkOrderId].Description, Reference = t.Reference, Note = t.Notes, Amount = t.Amount
                }).ToList(),
                Salaries = sheets.GroupBy(s => new DateTime(s.Year, s.Month, 1)).OrderBy(g => g.Key)
                    .Select(g => new CostLine { Name = g.Key.ToString("MMMM yyyy"), Amount = g.Sum(s => s.Net) }).ToList(),
                StaffPayments = payments,
                Staff = staff
            };
        }

        public async Task<CostByMonthReport> CostsByMonthAsync(int? projectId, DateTime from, DateTime to)
        {
            var projects = await ProjectsAsync(projectId);
            var report = new CostByMonthReport();
            var first = new DateTime(from.Year, from.Month, 1);
            var last = new DateTime(to.Year, to.Month, 1);
            if (last < first || projects.Count == 0) return report;
            for (var m = first; m <= last && report.Months.Count < 36; m = m.AddMonths(1)) report.Months.Add(m.ToString("yyyy-MM"));
            var start = first;
            var end = new DateTime(to.Year, to.Month, 1).AddMonths(1).AddDays(-1);
            if (report.Months.Count == 36) end = first.AddMonths(36).AddDays(-1);
            var ids = projects.Select(p => p.Id).ToList();
            static string Key(DateTime d) => d.ToString("yyyy-MM");

            CostByMonthRow Row(string name, IEnumerable<(DateTime Date, decimal Amount)> items, bool detail = false)
            {
                var row = new CostByMonthRow { Name = name, Detail = detail };
                foreach (var (date, amount) in items)
                {
                    var k = Key(date);
                    if (report.Months.Contains(k)) row.Months[k] = row.Months.GetValueOrDefault(k) + amount;
                }
                return row;
            }

            if (_materials is not null)
            {
                var filter = Filter(projects, start, end);
                report.Rows.Add(Row("Materials used", (await _materials.IssueLinesAsync(filter)).Select(i => (i.Date, i.Value))));
                report.Rows.Add(Row("Bought, not stocked", (await _materials.PurchaseLinesAsync(filter)).Where(l => !l.IsStocked).Select(l => (l.Date, l.Amount))));
            }

            var expenses = await _uow.SiteExpenses.Query().AsNoTracking().Include(e => e.Lines)
                .Where(e => !e.IsDeleted && e.Status == SiteExpenseStatus.Posted && ids.Contains(e.ProjectId) && e.ExpenseDate >= start && e.ExpenseDate <= end)
                .ToListAsync();
            var heads = await _uow.ExpenseHeads.Query().AsNoTracking().ToDictionaryAsync(h => h.Id, h => h.Name);
            var lines = expenses.SelectMany(e => e.Lines.Select(l => (e.ExpenseDate, l.ExpenseHeadId, l.Amount))).ToList();
            report.Rows.Add(Row("Site expenses", lines.Select(l => (l.ExpenseDate, l.Amount))));
            foreach (var g in lines.GroupBy(l => l.ExpenseHeadId).OrderBy(g => heads.GetValueOrDefault(g.Key)))
                report.Rows.Add(Row(heads.GetValueOrDefault(g.Key) ?? "?", g.Select(l => (l.ExpenseDate, l.Amount)), detail: true));

            var woIds = await _uow.ContractorWorkOrders.Query().AsNoTracking().Where(w => !w.IsDeleted && ids.Contains(w.ProjectId)).Select(w => w.Id).ToListAsync();
            var bills = await _uow.ContractorTransactions.Query().AsNoTracking()
                .Where(t => !t.IsDeleted && t.Status == ContractorTransactionStatus.Posted && t.Kind == ContractorTransactionKind.Bill && woIds.Contains(t.WorkOrderId)
                            && t.TransactionDate >= start && t.TransactionDate <= end)
                .Select(t => new { t.TransactionDate, t.Amount }).ToListAsync();
            report.Rows.Add(Row("Contractor bills", bills.Select(b => (b.TransactionDate, b.Amount))));

            var sheets = await _uow.SalarySheets.Query().AsNoTracking().Include(s => s.Lines)
                .Where(s => !s.IsDeleted && s.Status == SalarySheetStatus.Posted && ids.Contains(s.ProjectId)).ToListAsync();
            report.Rows.Add(Row("Salaries", sheets.Select(s => (new DateTime(s.Year, s.Month, 1), s.Gross - s.OtherDeducted))));
            return report;
        }
    }
}
