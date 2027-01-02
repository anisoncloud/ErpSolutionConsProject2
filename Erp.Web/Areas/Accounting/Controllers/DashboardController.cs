using Erp.Core.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Accounting.Controllers
{
    [Area("Accounting")]
    [Authorize(Policy = SectionPermissions.AccountingAny)]
    public class DashboardController : Controller
    {
        public IActionResult Index() => View();
    }
}
