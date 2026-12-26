using Erp.Modules.Construction.DTOs;
using Erp.Modules.Construction.Entities;
using Erp.Modules.Construction.Security;
using Erp.Modules.Construction.Services;
using Erp.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Areas.Construction.Controllers
{
    /// <summary>What each site received, delivery by delivery. A record only: the office enters the goods in Purchase &amp; Inventory from it.</summary>
    [Area("Construction")]
    [Authorize(Policy = ConstructionPermissions.RegisterView)]
    public class MaterialRegisterController : Controller
    {
        private readonly IMaterialRegisterService _registers;
        public MaterialRegisterController(IMaterialRegisterService registers) => _registers = registers;

        [HttpGet]
        public async Task<IActionResult> Index(MaterialRegisterFilter filter)
        {
            await FillFilter(filter);
            return View(await _registers.ListAsync(filter));
        }

        /// <summary>Every material received, date by date, with the total of each.</summary>
        [HttpGet]
        public async Task<IActionResult> Items(MaterialRegisterFilter filter)
        {
            await FillFilter(filter);
            return View(await _registers.ReceivedAsync(filter));
        }

        private async Task FillFilter(MaterialRegisterFilter filter)
        {
            ViewBag.Filter = filter;
            ViewBag.Projects = await _registers.ProjectsAsync(openOnly: false);
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var dto = await _registers.GetAsync(id);
            return dto is null ? NotFound() : View(dto);
        }

        /// <summary>The date and project can be passed on from the last register, to write several of the same day.</summary>
        [HttpGet, Authorize(Policy = ConstructionPermissions.RegisterManage)]
        public async Task<IActionResult> Create(int? projectId, DateTime? date)
        {
            var dto = new MaterialRegisterEditDto { ProjectId = projectId ?? 0, ReceivedDate = date ?? DateTime.Today };
            await FillForm(dto);
            var projects = ((MaterialRegisterFormOptions)ViewBag.Options).Projects;
            if (dto.ProjectId == 0 && projects.Count == 1) dto.ProjectId = projects[0].Id;
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.RegisterManage)]
        public Task<IActionResult> Create(MaterialRegisterEditDto dto, bool another = false) { dto.Id = 0; return Save(dto, another); }

        [HttpGet, Authorize(Policy = ConstructionPermissions.RegisterManage)]
        public async Task<IActionResult> Edit(int id)
        {
            var dto = await _registers.GetForEditAsync(id);
            if (dto is null) return RedirectToAction(nameof(Details), new { id });
            await FillForm(dto);
            return View("Form", dto);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.RegisterManage)]
        public Task<IActionResult> Edit(int id, MaterialRegisterEditDto dto) { dto.Id = id; return Save(dto, false); }

        private async Task<IActionResult> Save(MaterialRegisterEditDto dto, bool another)
        {
            ModelState.IgnoreEmptyLineBoxes();
            try
            {
                if (!ModelState.IsValid) throw new ConstructionDomainException("Check the date and the quantities.");
                var id = await _registers.SaveAsync(dto);
                TempData["Success"] = "Material register saved.";
                return another
                    ? RedirectToAction(nameof(Create), new { projectId = dto.ProjectId, date = dto.ReceivedDate.ToString("yyyy-MM-dd") })
                    : RedirectToAction(nameof(Details), new { id });
            }
            catch (ConstructionDomainException ex)
            {
                ModelState.AddModelError("", ex.Message);
                await FillForm(dto);
                return View("Form", dto);
            }
        }

        private async Task FillForm(MaterialRegisterEditDto dto)
        {
            ViewBag.Options = await _registers.FormOptionsAsync(dto.ProjectId == 0 ? null : dto.ProjectId);
            dto.Lines = (dto.Lines ?? new()).Where(l => !string.IsNullOrWhiteSpace(l.MaterialName) || l.Quantity != 0).ToList();
            if (dto.Lines.Count == 0) dto.Lines.Add(new MaterialRegisterLineDto());
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.RegisterManage)]
        public Task<IActionResult> Cancel(int id, string reason) => Act(id, () => _registers.CancelAsync(id, reason), "Register cancelled.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.RegisterMarkEntered)]
        public Task<IActionResult> MarkEntered(int id, string? reference) => Act(id, () => _registers.MarkEnteredAsync(id, reference), "Marked as entered in the system.");

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = ConstructionPermissions.RegisterMarkEntered)]
        public Task<IActionResult> UndoEntered(int id) => Act(id, () => _registers.UndoEnteredAsync(id), "The mark is off; the register can be changed again.");

        private async Task<IActionResult> Act(int id, Func<Task> action, string success)
        {
            try { await action(); TempData["Success"] = success; }
            catch (ConstructionDomainException ex) { TempData["Error"] = ex.Message; }
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
