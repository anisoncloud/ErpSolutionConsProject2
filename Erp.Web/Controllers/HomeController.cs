using Erp.Modules.Stakeholders.Security;
using Erp.Web.Models;
using Erp.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

namespace Erp.Web.Controllers
{
    public class HomeController : Controller
    {
        public IActionResult Index()
        {
            // An outside stakeholder's dashboard is their deposits, also when another role opens more of the menu.
            if (User.HasClaim(ErpClaimsPrincipalFactory.OutsideStakeholderClaim, "true") && User.HasClaim(StakeholderPermissions.ClaimType, StakeholderPermissions.PortalOwn))
                return RedirectToAction("Index", "My", new { area = "Stakeholders" });
            return View();
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [AllowAnonymous]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
