using Erp.Core.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Sales.Controllers
{
    [Area("Sales")]
    [Authorize(Policy = SectionPermissions.SalesAny)]
    public class DashboardController : Controller
    {
        public IActionResult Index() => View();
    }
}
