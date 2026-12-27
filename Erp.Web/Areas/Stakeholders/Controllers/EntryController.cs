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
    /// <summary>Opening balances, deposits and withdrawals. The service checks who may post which kind.</summary>
    [Area("Stakeholders")]
    [Authorize(Policy = StakeholderPermissions.EntryView)]
    public class EntryController : Controller
    {
        private readonly IStakeholderEntryService _entries;
        public EntryController(IStakeholderEntryService entries) => _entries = entries;

        [HttpGet]
        public async Task<IActionResult> Index(EntryType? type, EntryStatus? status, DateTime? from, DateTime? to, string? term, bool waiting = false)
        {
            ViewBag.Type = type;
            ViewBag.Status = status;
            ViewBag.From = from;
            ViewBag.To = to;
            ViewBag.Term = term;
            ViewBag.Waiting = waiting;
            ViewBag.WaitingCount = await _entries.CountWaitingAsync();
            return View(await _entries.ListAsync(type, status, from, to, term, waiting));
        }

        [HttpGet]
        public async Task<IActionResult> Slip(int id) => this.SlipFile(await _entries.GetSlipAsync(id));

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _entries.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        [HttpGet, Authorize(Policy = StakeholderPermissions.EntryManage)]
        public async Task<IActionResult> Create(int stakeholderId, EntryType type = EntryType.Deposit)
        {
            try
            {
                ViewBag.Options = await _entries.FormOptionsAsync(stakeholderId, type);
                return View("Form", await _entries.NewAsync(stakeholderId, type));
            }
            catch (StakeholderDomainException) { return NotFound(); }
        }

        [HttpGet, Authorize(Policy = StakeholderPermissions.EntryManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _entries.GetForEditAsync(id);
            if (dto is null) return NotFound();
            ViewBag.Options = await _entries.FormOptionsAsync(dto.StakeholderId, dto.Type);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = StakeholderPermissions.EntryManage)]
        [RequestSizeLimit(SlipFiles.RequestLimit)]
        public async Task<IActionResult> Save(EntryEditDto dto, IFormFile? slip, bool post = false)
        {
            int id;
            try
            {
                if (!ModelState.IsValid) throw new StakeholderDomainException("Check the amount and the date.");
                id = await _entries.SaveAsync(dto, await slip.ReadSlipAsync());
            }
            catch (StakeholderDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                // What the browser sent back does not say this; read it again so the page still shows the slip.
                if (dto.Id != 0 && await _entries.GetForEditAsync(dto.Id) is { } saved)
                    (dto.Number, dto.SubmittedByStakeholder, dto.HasSlip) = (saved.Number, saved.SubmittedByStakeholder, saved.HasSlip);
                try { ViewBag.Options = await _entries.FormOptionsAsync(dto.StakeholderId, dto.Type); }
                catch (StakeholderDomainException) { return NotFound(); }
                return View("Form", dto);
            }
            if (!post) TempData["Success"] = "Saved as a draft. It counts in the balance once it is posted.";
            else
                try
                {
                    await _entries.PostAsync(id);
                    TempData["Success"] = "Saved and posted; its journal is waiting for approval in Accounting.";
                }
                catch (StakeholderDomainException ex) { TempData["Error"] = "Saved as a draft, but not posted: " + ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> Post(int id) => Act(id, () => _entries.PostAsync(id), "Posted; the journal is waiting for approval in Accounting.");

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> Send(int id) => Act(id, () => _entries.SendToAccountingAsync(id), "Sent to Accounting.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = StakeholderPermissions.EntryManage)]
        public Task<IActionResult> Cancel(int id, string? reason) => Act(id, () => _entries.CancelAsync(id, reason), "Cancelled.");

        [HttpPost, ValidateAntiForgeryToken]
        public Task<IActionResult> Reverse(int id, string? reason) => Act(id, () => _entries.ReverseAsync(id, reason), "Reversed.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (StakeholderDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
