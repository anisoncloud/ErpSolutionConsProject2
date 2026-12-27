using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Security;
using Erp.Modules.Stakeholders.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Stakeholders.Controllers
{
    /// <summary>The stakeholder's own pages. Whose record it is comes from the signed-in user only (see the service).</summary>
    [Area("Stakeholders")]
    [Authorize(Policy = StakeholderPermissions.PortalOwn)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public class MyController : Controller
    {
        private readonly IStakeholderPortalService _portal;
        public MyController(IStakeholderPortalService portal) => _portal = portal;

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var dto = await _portal.GetMineAsync();
            return dto is null ? View("NotLinked") : View(dto);
        }

        [HttpGet]
        public async Task<IActionResult> Receipt(int id)
        {
            var dto = await _portal.GetMyReceiptAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Contact(string? phone, string? address)
        {
            try { await _portal.UpdateMyContactAsync(phone, address); TempData["Success"] = "Your contact details were saved."; }
            catch (StakeholderDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }
    }
}
