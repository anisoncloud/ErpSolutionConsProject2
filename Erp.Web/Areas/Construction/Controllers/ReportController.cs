using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Construction.Controllers
{
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.ReportView)]
    public class ReportController : Controller
    {
        private readonly IProjectReportService _reports;
        private readonly IProjectService _projects;
        public ReportController(IProjectReportService reports, IProjectService projects)
        {
            _reports = reports;
            _projects = projects;
        }

        private async Task Filters(int? projectId, DateTime? from, DateTime? to)
        {
            ViewBag.ProjectId = projectId;
            ViewBag.From = from;
            ViewBag.To = to;
            ViewBag.Projects = await _projects.ListAsync(includeInactive: true);
        }

        /// <summary>Every project's cost against its budget.</summary>
        [HttpGet]
        public async Task<IActionResult> Index(DateTime? from, DateTime? to)
        {
            await Filters(null, from, to);
            return View(await _reports.ProjectCostsAsync(from, to));
        }

        /// <summary>Everything spent on one project, materials counted in full when ordered.</summary>
        [HttpGet]
        public Task<IActionResult> Spending(int? projectId, DateTime? from, DateTime? to) => SpendingView(projectId, from, to);

        /// <summary>Every purchase behind the project's spending, by product.</summary>
        [HttpGet]
        public Task<IActionResult> SpendingPurchases(int? projectId, DateTime? from, DateTime? to) => SpendingView(projectId, from, to);

        /// <summary>The project's staff: total per person, and every salary and advance paid.</summary>
        [HttpGet, Authorize(Policy = ConstructionPermissions.StaffReport)]
        public Task<IActionResult> SpendingStaff(int? projectId, DateTime? from, DateTime? to) => SpendingView(projectId, from, to);

        /// <summary>The project's contractors: total per work order, and every bill and payment.</summary>
        [HttpGet]
        public Task<IActionResult> SpendingContractors(int? projectId, DateTime? from, DateTime? to) => SpendingView(projectId, from, to);

        /// <summary>The spending report, shown by the view named after the action.</summary>
        private async Task<IActionResult> SpendingView(int? projectId, DateTime? from, DateTime? to)
        {
            await Filters(projectId, from, to);
            return View(projectId is int p ? await _reports.SpendingAsync(p, from, to) : null);
        }

        [HttpGet]
        public async Task<IActionResult> Purchases(int? projectId, DateTime? from, DateTime? to, string? term, bool detail = false)
        {
            await Filters(projectId, from, to);
            ViewBag.Term = term;
            ViewBag.Detail = detail;
            return View(await _reports.MaterialPurchasesAsync(projectId, from, to, term));
        }

        [HttpGet]
        public async Task<IActionResult> Consumption(int? projectId, DateTime? from, DateTime? to, string? term, bool detail = false)
        {
            await Filters(projectId, from, to);
            ViewBag.Term = term;
            ViewBag.Detail = detail;
            return View(await _reports.MaterialConsumptionAsync(projectId, from, to, term));
        }

        [HttpGet]
        public async Task<IActionResult> Balance(int? projectId, DateTime? from, DateTime? to)
        {
            var start = from ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            var end = to ?? DateTime.Today;
            await Filters(projectId, start, end);
            return View(projectId is int p ? await _reports.MaterialBalanceAsync(p, start, end) : Array.Empty<Erp.Core.Contracts.Inventory.MaterialBalanceRow>());
        }

        [HttpGet]
        public async Task<IActionResult> Monthly(int? projectId, DateTime? from, DateTime? to)
        {
            var end = to ?? DateTime.Today;
            var start = from ?? new DateTime(end.Year, end.Month, 1).AddMonths(-5);
            await Filters(projectId, start, end);
            return View(await _reports.CostsByMonthAsync(projectId, start, end));
        }
    }
}
