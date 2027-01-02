using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Construction.Controllers
{
    /// <summary>The kinds of site expense and the Accounting account each goes to.</summary>
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.HeadList)]
    public class ExpenseHeadController : Controller
    {
        private readonly ISiteExpenseService _expenses;
        public ExpenseHeadController(ISiteExpenseService expenses) => _expenses = expenses;

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _expenses.ListHeadsAsync(includeInactive: true));

        [HttpGet, Authorize(Policy = ConstructionPermissions.SetupManage)]
        public async Task<IActionResult> Create() { await FillForm(); return View("Form", new ExpenseHeadDto()); }

        [HttpGet, Authorize(Policy = ConstructionPermissions.SetupManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var head = await _expenses.GetHeadAsync(id);
            if (head is null) return NotFound();
            await FillForm();
            return View("Form", head);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.SetupManage)]
        public async Task<IActionResult> Save(ExpenseHeadDto dto)
        {
            try
            {
                await _expenses.SaveHeadAsync(dto);
                TempData["Success"] = "Expense head saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm();
                return View("Form", dto);
            }
        }

        private async Task FillForm() => ViewBag.Accounts = await _expenses.ListExpenseAccountsAsync();
    }
}
