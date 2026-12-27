using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Security;
using Erp.Modules.Stakeholders.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Stakeholders.Controllers
{
    [Area("Stakeholders")]
    [Authorize(Policy = StakeholderPermissions.SetupManage)]
    public class SettingsController : Controller
    {
        private readonly IStakeholderService _stakeholders;
        public SettingsController(IStakeholderService stakeholders) => _stakeholders = stakeholders;

        [HttpGet]
        public async Task<IActionResult> Index() => View(await _stakeholders.GetSettingsAsync());

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(StakeholderSettingsDto dto)
        {
            try
            {
                await _stakeholders.SaveSettingsAsync(dto);
                TempData["Success"] = "Settings saved.";
                return RedirectToAction(nameof(Index));
            }
            catch (StakeholderDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                var known = await _stakeholders.GetSettingsAsync();
                (dto.Accounts, dto.CashAccounts) = (known.Accounts, known.CashAccounts);
                return View(dto);
            }
        }
    }
}
