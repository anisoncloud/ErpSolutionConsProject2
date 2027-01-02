using Erp.Modules.Stakeholders.DTOs;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Enums;
using Erp.Modules.Stakeholders.Security;
using Erp.Modules.Stakeholders.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Erp.Web.Services;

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

        /// <summary>Contact details and password, apart from the deposits.</summary>
        [HttpGet]
        public async Task<IActionResult> Profile()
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

        [HttpGet]
        public async Task<IActionResult> Slip(int id) => this.SlipFile(await _portal.GetMySlipAsync(id));

        [HttpGet, Authorize(Policy = StakeholderPermissions.PortalDeposit)]
        public async Task<IActionResult> Deposit()
        {
            var options = await _portal.SubmitOptionsAsync();
            if (options is null) return RedirectToAction(nameof(Index));
            ViewBag.Options = options;
            var forDues = options.OpenMonths.Count > 0;
            return View(new EntryEditDto
            {
                Use = forDues ? DepositUse.OldestDues : DepositUse.Extra, Amount = forDues ? options.TotalDue : 0, Method = PaymentMethod.BankTransfer
            });
        }

        [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(SlipFiles.RequestLimit), Authorize(Policy = StakeholderPermissions.PortalDeposit)]
        public async Task<IActionResult> Deposit(EntryEditDto dto, IFormFile? slip)
        {
            try
            {
                if (!ModelState.IsValid) throw new StakeholderDomainException("Check the amount and the date.");
                await _portal.SubmitDepositAsync(dto, await slip.ReadSlipAsync());
                TempData["Success"] = "Sent to the office. It is added to your balance once they have checked the slip.";
                return RedirectToAction(nameof(Index));
            }
            catch (StakeholderDomainException ex)
            {
                var options = await _portal.SubmitOptionsAsync();
                if (options is null) { TempData["Error"] = ex.Message; return RedirectToAction(nameof(Index)); }
                ModelState.AddModelError("", ex.Message);
                ViewBag.Options = options;
                return View(dto);
            }
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> TakeBack(int id)
        {
            try { await _portal.WithdrawSubmissionAsync(id); TempData["Success"] = "The deposit was taken back."; }
            catch (StakeholderDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Contact(string? phone, string? address)
        {
            try { await _portal.UpdateMyContactAsync(phone, address); TempData["Success"] = "Your contact details were saved."; }
            catch (StakeholderDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Profile));
        }
    }
}
