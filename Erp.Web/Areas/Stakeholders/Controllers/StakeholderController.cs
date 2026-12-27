using Erp.Core.Security;
using Erp.Infrastructure.Identity;
using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Security;
using Erp.Modules.Stakeholders.Services;
using Erp.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Stakeholders.Controllers
{
    /// <summary>The office's side: profiles, monthly plans, balances and the stakeholder's login.</summary>
    [Area("Stakeholders")]
    [Authorize(Policy = StakeholderPermissions.StakeholderView)]
    public class StakeholderController : Controller
    {
        private readonly IStakeholderService _stakeholders;
        private readonly IUserAdministrationService _admin;

        public StakeholderController(IStakeholderService stakeholders, IUserAdministrationService admin)
        {
            _stakeholders = stakeholders;
            _admin = admin;
        }

        private bool CanManageUsers => User.HasClaim(AdminPermissions.ClaimType, AdminPermissions.UserManage);

        [HttpGet]
        public async Task<IActionResult> Index(string? term, string? show)
        {
            ViewBag.Term = term;
            ViewBag.Show = show;
            return View(await _stakeholders.ListAsync(term, show));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _stakeholders.GetAsync(id);
            if (dto is null) return NotFound();
            ViewBag.CanManageUsers = CanManageUsers;
            if (CanManageUsers)
            {
                if (dto.UserId is Guid userId) ViewBag.Login = await _admin.GetUserAsync(userId);
                else ViewBag.EmployeeLogins = await _admin.EmployeeLoginsForStakeholderAsync();
            }
            return View(dto);
        }

        [HttpGet, Authorize(Policy = StakeholderPermissions.StakeholderManage)]
        public IActionResult Create() => View("Form", new StakeholderEditDto());

        [HttpGet, Authorize(Policy = StakeholderPermissions.StakeholderManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _stakeholders.GetForEditAsync(id);
            return dto is null ? NotFound() : View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = StakeholderPermissions.StakeholderManage)]
        public async Task<IActionResult> Save(StakeholderEditDto dto)
        {
            try
            {
                var id = await _stakeholders.SaveAsync(dto);
                TempData["Success"] = dto.Id == 0 ? "Stakeholder added. Enter an opening balance or a monthly plan if there is one." : "Saved.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (StakeholderDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                return View("Form", dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = StakeholderPermissions.StakeholderManage)]
        public Task<IActionResult> SetPlan(int id, PlanInput input) => Act(id, () => ModelState.IsValid
            ? _stakeholders.SetPlanAsync(id, input)
            : throw new StakeholderDomainException("Check the monthly amount, the due day and the months."), "Monthly plan saved.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = StakeholderPermissions.StakeholderManage)]
        public Task<IActionResult> StopPlan(int id, DateTime? fromMonth) =>
            Act(id, () => _stakeholders.StopPlanAsync(id, fromMonth), "Monthly plan stopped. Months before that stay as they were.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public async Task<IActionResult> CreateLogin(int id, string email, string? password)
        {
            try
            {
                var result = await _admin.CreateForStakeholderAsync(id, email, password, this.Actor());
                ViewBag.StakeholderId = id;
                // Shown once, on this page only: the password is never stored or put in a cookie.
                return View("PasswordIssued", (email.Trim(), result.Password));
            }
            catch (UserAdminException ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public Task<IActionResult> LinkLogin(int id, Guid userId) =>
            Act(id, () => _admin.LinkStakeholderAsync(id, userId, this.Actor()), "Linked. They see their deposits under Stakeholders > My deposits within two minutes.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = AdminPermissions.UserManage)]
        public Task<IActionResult> UnlinkLogin(int id) =>
            Act(id, () => _admin.UnlinkStakeholderAsync(id, this.Actor()), "The login no longer sees this record.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (Exception ex) when (ex is StakeholderDomainException or UserAdminException) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
