using Erp.Core.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.PurchaseInventory.Controllers
{
    [Area("PurchaseInventory")]
    [Authorize(Policy = SectionPermissions.PurchaseAny)]
    public class DashboardController : Controller
    {
        public IActionResult Index() => View();
    }
}
