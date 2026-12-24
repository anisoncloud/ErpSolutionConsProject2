using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Enums;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Erp.Web.Models;

namespace Erp.Web.Areas.Construction.Controllers
{
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.ExpenseView)]
    public class SiteExpenseController : Controller
    {
        private readonly ISiteExpenseService _expenses;
        public SiteExpenseController(ISiteExpenseService expenses) => _expenses = expenses;

        [HttpGet]
        public async Task<IActionResult> Index(int? projectId, SiteExpenseStatus? status, DateTime? from, DateTime? to, string? term)
        {
            ViewBag.ProjectId = projectId;
            ViewBag.Status = status;
            ViewBag.From = from;
            ViewBag.To = to;
            ViewBag.Term = term;
            ViewBag.Options = await _expenses.FormOptionsAsync(projectId);
            return View(await _expenses.ListAsync(projectId, status, from, to, term));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _expenses.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ExpenseManage)]
        public async Task<IActionResult> Create(int? projectId)
        {
            var dto = new SiteExpenseEditDto { ProjectId = projectId ?? 0 };
            await FillForm(dto);
            var options = (SiteExpenseFormOptions)ViewBag.Options;
            if (options.CashAccounts.Count == 1) dto.PaymentAccountCode = options.CashAccounts[0].Code;
            return View("Form", dto);
        }

        /// <summary>The new expense form filled in from another expense; nothing is saved until the user saves it.</summary>
        [HttpGet, Authorize(Policy = ConstructionPermissions.ExpenseManage)]
        public async Task<IActionResult> Copy(int id)
        {
            var source = await _expenses.GetAsync(id);
            var dto = await _expenses.GetCopyAsync(id);
            if (source is null || dto is null) return NotFound();
            await FillForm(dto);
            ViewBag.CopyOf = source;
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ExpenseManage)]
        public Task<IActionResult> Create(SiteExpenseEditDto dto, bool post = false) { dto.Id = 0; return Save(dto, post); }

        [HttpGet, Authorize(Policy = ConstructionPermissions.ExpenseManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _expenses.GetForEditAsync(id);
            if (dto is null) return NotFound();
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ExpenseManage)]
        public Task<IActionResult> Edit(int id, SiteExpenseEditDto dto, bool post = false) { dto.Id = id; return Save(dto, post); }

        private async Task<IActionResult> Save(SiteExpenseEditDto dto, bool post)
        {
            ModelState.IgnoreEmptyLineBoxes();
            int id;
            try
            {
                if (!ModelState.IsValid) throw new ConstructionDomainException("Check the amounts, quantities and the date.");
                id = await _expenses.SaveAsync(dto);
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
            if (!post)
            {
                TempData["Success"] = "Expense saved as a draft.";
                return RedirectToAction(nameof(Details), new { id });
            }
            try
            {
                await _expenses.PostAsync(id);
                TempData["Success"] = "Expense saved and posted; its journal is waiting for approval in Accounting.";
            }
            catch (ConstructionDomainException ex) { TempData["Error"] = "Saved as a draft, but not posted: " + ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task FillForm(SiteExpenseEditDto dto)
        {
            ViewBag.Options = await _expenses.FormOptionsAsync(dto.ProjectId == 0 ? null : dto.ProjectId);
            dto.Lines = (dto.Lines ?? new()).Where(l => l.ExpenseHeadId != 0 || l.Amount != 0).ToList();
            // One entry row to start; the form adds/removes rows on the page.
            if (dto.Lines.Count == 0) dto.Lines.Add(new SiteExpenseLineEditDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ExpensePost)]
        public Task<IActionResult> Post(int id) => Act(id, () => _expenses.PostAsync(id), "Posted; the journal is waiting for approval in Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ExpensePost)]
        public Task<IActionResult> Send(int id) => Act(id, () => _expenses.SendToAccountingAsync(id), "Sent to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ExpenseManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _expenses.CancelAsync(id, reason), "Expense cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.ExpensePost)]
        public Task<IActionResult> Reverse(int id, string reason) => Act(id, () => _expenses.ReverseAsync(id, reason), "Expense reversed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (ConstructionDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
