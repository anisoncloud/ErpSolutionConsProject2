using Erp.Core.Identity;
using Erp.Core.Interfaces;
using Erp.Core.Security;
using Erp.Infrastructure.Data;
using Erp.Infrastructure.Identity;
using Erp.Modules.HRM.DTOs;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.Enums;
using Erp.Modules.HRM.MappingDto;
using Erp.Modules.HRM.Services;
using Erp.Modules.HRM.ViewModels;
using Erp.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using static Microsoft.CodeAnalysis.CSharp.SyntaxTokenParser;

namespace Erp.Web.Areas.HRM.Controllers
{
    [Area("HRM")]
    [Authorize(Policy = SectionPermissions.HrmProfile)]
    public class EmployeeController : Controller
    {
        
        private readonly AppDbContext _db;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<ApplicationRole> _roleManager;
        private readonly IEmployeeService _employeeService;
        private readonly ICompanyService _companyService;
        private readonly IDepartmentService _departmentSerive;
        private readonly IDesignationService _designationService;
        private readonly IUserAdministrationService _userAdmin;
        public EmployeeController(AppDbContext db, 
            UserManager<ApplicationUser> userManager,
            RoleManager<ApplicationRole> roleManager,
            IEmployeeService employeeService,
            ICompanyService companyService,
            IDepartmentService departmentService,
            IDesignationService designationService,
            IUserAdministrationService userAdmin,
            IUnitOfWork uow
            )
        {
            _db = db;
            _userManager = userManager;
            _roleManager = roleManager;
            _employeeService = employeeService;
            _companyService = companyService;
            _departmentSerive = departmentService;
            _designationService = designationService;
            _userAdmin = userAdmin;
        }

        public async Task<IActionResult> Index()
        {
            if (IsPriviledgeViewer())
            {
                var employees = await _db.Employees
                .Include(e => e.Department)
                .Include(e => e.Designation)
                .Include(e=>e.Company)
                .OrderBy(e => e.FullName)
                .ToListAsync();
                return View(employees);
            }
            // Non-Admin/HR (Manager, Executive) never see the full list —
            // send them straight to their own profile instead
            var myRecord = await GetCurrentEmployeeAsync();
            if (myRecord==null)
            {
                return NotFound("No Employee profile linked to this account");
            }
            return RedirectToAction(nameof(Details), new { id = myRecord.Id });

        }
        public async Task<IActionResult> Details(int id)
        {
            var employee = await _db.Employees
                .Include(e=> e.Department)
                .Include (e=> e.Designation)
                .FirstOrDefaultAsync(e=>e.Id==id);
            if (employee==null)
            {
                return NotFound();
            }
            // ---- Resource-based check: Admin/HR bypass, everyone else must own the record ----
            if (!IsPriviledgeViewer())
            {
                var userId = _userManager.GetUserId(User);
                var isOwner = employee.UserId.HasValue
                              && userId != null
                              && employee.UserId.Value == Guid.Parse(userId);

                if (!isOwner)
                    return Forbid(); // 403 — logged in, but not authorized for this specific record
            }

            ViewBag.CanSeeSalary = IsPriviledgeViewer() || User.IsInRole("Manager");
            ViewBag.IsOwnProfile = employee.UserId.HasValue
                && _userManager.GetUserId(User) == employee.UserId.Value.ToString();

            return View(employee);
        }

        private async Task PopulateDropdows()
        {
            ViewBag.Companies = await _companyService.GetCompanyAscSortNameAsync();
            ViewBag.Departments = await _departmentSerive.GetDepartmentAscSortNameAsync();
            ViewBag.Designations = await _designationService.GetDesignationAscSortNameAsync();
        }

        // Create Employee
        [HttpGet, Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> Create()
        {
            var model = new EmployeeFormViewModel
            {
                RolesList = await GetRolesAsync()
            };
            await PopulateDropdows();
            return View(model);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> Create(EmployeeFormViewModel model)
        {
            // blank / placeholder manager => null (avoids FK failure on 0)
            if (model.EmpManagerId is null or <= 0)
            {
                model.EmpManagerId = null;
            }
                
            if (!ModelState.IsValid)
            {
                return await ReturnCreateViewAsync(model);
                //await PopulateDropdows();
                //return View(model);
            }
            // The employee and their login (with its role) are made together or not at all: every step is checked, and any
            // failure rolls back the whole transaction, so there is never a login without an employee or an employee
            // without a login. UserManager and the HRM unit of work share this request's AppDbContext, so one
            // transaction covers both.
            if (string.IsNullOrWhiteSpace(model.SelectedRole) || await _roleManager.FindByNameAsync(model.SelectedRole) is null)
            {
                ModelState.AddModelError(nameof(model.SelectedRole), "Please select a role.");
                return await ReturnCreateViewAsync(model);
            }

            await using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                // 1. The login (ApplicationUser)
                var user = new ApplicationUser
                {
                    UserName = model.Email,
                    Email = model.Email,
                    FullName = model.FullName,
                    EmployeeCode = model.EmployeeCode,
                    DepartmentId = model.DepartmentId,
                    CompanyId = model.CompanyId,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = User.Identity?.Name,
                    // HR typed a temporary password: the employee chooses their own at the first sign-in.
                    MustChangePassword = true
                };
                var createResult = await _userManager.CreateAsync(user, model.TemporaryPassword);
                if (!createResult.Succeeded)
                    return await FailCreateAsync(transaction, model, createResult.Errors.Select(e => e.Description));

                // 2. Its role (drives section access)
                var roleResult = await _userManager.AddToRoleAsync(user, model.SelectedRole);
                if (!roleResult.Succeeded)
                    return await FailCreateAsync(transaction, model, roleResult.Errors.Select(e => e.Description));

                // 3. The HRM employee, linked to the login
                model.UserId = user.Id;
                var result = await _employeeService.CreateEmployeeAsync(model.ToCreateDto());
                if (!result.Success)
                    return await FailCreateAsync(transaction, model, new[] { result.Error ?? "Could not create the employee." });

                await transaction.CommitAsync();
            }
            catch (DbUpdateException ex)
            {
                return await FailCreateAsync(transaction, model,
                    new[] { "Nothing was saved: the database refused the employee or the login. " + (ex.InnerException?.Message ?? ex.Message) });
            }

            TempData["Success"] = "Employee and login created successfully.";
            return RedirectToAction(nameof(Index));
        }

        /// <summary>Undoes everything saved so far (login, role, employee) and shows the form again with the reasons.</summary>
        private async Task<IActionResult> FailCreateAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
            EmployeeFormViewModel model, IEnumerable<string> errors)
        {
            await transaction.RollbackAsync();
            _db.ChangeTracker.Clear();   // nothing half-made stays tracked in this request
            foreach (var e in errors) ModelState.AddModelError(string.Empty, e);
            model.UserId = Guid.Empty;
            return await ReturnCreateViewAsync(model);
        }
        private async Task<IActionResult> ReturnCreateViewAsync(EmployeeFormViewModel model)
        {
            model.RolesList = await GetRolesAsync();   // otherwise the role dropdown is empty
            await PopulateDropdows();
            return View(model);
        }

        // Edit Employee, with the roles of their login
        private bool CanManageUsers => User.HasClaim(AdminPermissions.ClaimType, AdminPermissions.UserManage);

        [HttpGet, Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> Edit(int id)
        {
            var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
            if (employee is null) return NotFound();
            var model = employee.ToEditViewModel();
            await FillEditAsync(model, employee, readRoles: true);
            return View(model);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> Edit(int id, EmployeeEditViewModel model)
        {
            model.Id = id;
            model.Roles ??= new();
            var saved = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);
            if (saved is null) return NotFound();
            if (model.EmpManagerId is <= 0) model.EmpManagerId = null;
            var emailChanged = !string.Equals(model.Email?.Trim(), saved.Email, StringComparison.OrdinalIgnoreCase);
            if (saved.UserId is not null && !CanManageUsers && emailChanged)
                ModelState.AddModelError(nameof(model.Email), "The email is the sign-in name: only someone who manages users can change it.");
            if (!ModelState.IsValid) return await EditAgainAsync(model, saved);

            // The employee, their login and its roles are saved together or not at all (one AppDbContext, one transaction).
            IReadOnlyList<string> conflicts = Array.Empty<string>();
            await using (var transaction = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    var actor = this.Actor();
                    var (success, error) = await _employeeService.UpdateEmployeeAsync(model.ToUpdateDto(actor.Name));
                    if (!success) throw new UserAdminException(error ?? "Could not save the employee.");
                    await _userAdmin.SyncWithEmployeeAsync(id, emailChanged, actor);
                    if (saved.UserId is Guid userId && CanManageUsers)
                    {
                        var held = (await _userAdmin.GetUserAsync(userId))?.Roles ?? new();
                        if (!held.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(model.Roles))
                        {
                            if (model.Roles.Count == 0) throw new UserAdminException("Choose at least one role.");
                            conflicts = await _userAdmin.SetRolesAsync(userId, model.Roles, actor);
                        }
                    }
                    await transaction.CommitAsync();
                }
                catch (Exception ex) when (ex is UserAdminException or DbUpdateException)
                {
                    await transaction.RollbackAsync();
                    _db.ChangeTracker.Clear();
                    ModelState.AddModelError(string.Empty, ex is UserAdminException ? ex.Message
                        : "Nothing was saved: the database refused the change. " + (ex.InnerException?.Message ?? ex.Message));
                    return await EditAgainAsync(model, saved);
                }
            }
            TempData["Success"] = "Employee saved.";
            if (conflicts.Count > 0) TempData["Warning"] = $"This user now holds {conflicts.Count} risky combination(s) of duties; see Administration > Users.";
            return RedirectToAction(nameof(Index));
        }

        private async Task<IActionResult> EditAgainAsync(EmployeeEditViewModel model, Employee saved)
        {
            await FillEditAsync(model, saved, readRoles: false);
            return View(nameof(Edit), model);
        }

        private async Task FillEditAsync(EmployeeEditViewModel model, Employee saved, bool readRoles)
        {
            await PopulateDropdows();
            ViewBag.Managers = await _db.Employees.AsNoTracking().Include(e => e.Department)
                .Where(e => e.Id != saved.Id && !e.IsDeleted && (e.IsActive || e.Id == saved.EmpManagerId)).OrderBy(e => e.FullName).ToListAsync();
            var login = saved.UserId is Guid userId ? await _userAdmin.GetUserAsync(userId) : null;
            ViewBag.Login = login;
            ViewBag.CanManageUsers = CanManageUsers;
            ViewBag.AllRoles = await _userAdmin.ListRolesAsync();
            if (readRoles) model.Roles = login?.Roles.ToList() ?? new();
        }

        private async Task<Employee?> GetCurrentEmployeeAsync()
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId))
            {
                return null;
            }
            return await _db.Employees
                .Include(x => x.Department)
                .Include(x => x.Designation)
                .FirstOrDefaultAsync(e => e.UserId == Guid.Parse(userId));
        }

        private bool IsPriviledgeViewer()
        {
            return User.IsInRole("Admin") || User.IsInRole("HR");
        }

        [HttpGet, Authorize(Policy = SectionPermissions.HrmManage)]
        public async Task<IActionResult> GetEmployeesByDepartment(int departmentId)
        {
            var employees = await _db.Employees
                .Where(e => e.DepartmentId == departmentId && e.IsActive)
                .OrderBy(e => e.FullName)
                .Select(e => new { id = e.Id, name = e.FullName, email = e.Email })
                .ToListAsync();

            return Json(employees);
        }

        [HttpGet, Authorize(Policy = SectionPermissions.HrmManage)]
        public async Task<IActionResult> GetManagerCandidates(int? departmentId, bool all = false)
        {
            int? headId = null;
            if (departmentId.HasValue)
            {
                headId = await _db.Departments
                    .Where(d => d.Id == departmentId.Value)
                    .Select(d => d.HeadEmployeeId)
                    .FirstOrDefaultAsync();
            }

            var query = _db.Employees.AsNoTracking().Where(e => e.IsActive);

            if (!all && departmentId.HasValue)
                query = query.Where(e => e.DepartmentId == departmentId.Value);

            var items = await query
                .OrderBy(e => e.Id == headId ? 0 : 1)      // head first
                .ThenBy(e => e.FullName)
                //.OrderBy(e => e.FullName)
                .Select(e => new
                {
                    id = e.Id,
                    name = e.FullName,
                    email = e.Email,
                    departmentId = e.DepartmentId,
                    department = e.Department.Name
                })
                .ToListAsync();

            //return Json(new { headId, items });
            return Json(new { items });
        }
        private async Task<List<SelectListItem>> GetRolesAsync()
        {
            return await _roleManager.Roles
                .Select(r => new SelectListItem 
                { 
                    Text = r.Name, 
                    Value = r.Name 
                }).ToListAsync();
        }

        ///
        [HttpGet, Authorize(Policy = SectionPermissions.HrmManage)]
        public async Task<IActionResult> ChangeHead(int id)
        {
            var dept = await _departmentSerive.GetDepartmentDtoByIdAsync(id);   // returns DepartmentDto?
            if (dept == null) return NotFound();

            ViewBag.Employees = await GetHeadCandidatesAsync(dept);
            return View(dept);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = SectionPermissions.HrmManage)]
        public async Task<IActionResult> ChangeHead(int id, int? newHeadId)
        {
            if (newHeadId is null or <= 0)
            {
                TempData["Error"] = "Select the new head first.";
                return RedirectToAction(nameof(ChangeHead), new { id });
            }

            var r = await _departmentSerive.ChangeDepartmentHeadAsync(id, newHeadId.Value);
            if (!r.Success)
            {
                TempData["Error"] = r.Error;
                return RedirectToAction(nameof(ChangeHead), new { id });
            }

            TempData["Success"] =
                $"Head changed. {r.Moved} reports moved, {r.Kept} cross-department reports left unchanged.";
            return RedirectToAction(nameof(Index));
        }

        private async Task<List<SelectListItem>> GetHeadCandidatesAsync(DepartmentDto dept)
        {
            var employees = await _employeeService.GetActiveByDepartmentAsync(dept.Id);
            return employees
                .Where(e => e.Id != dept.HeadEmployeeId)
                .OrderBy(e => e.FullName)
                .Select(e => new SelectListItem(e.FullName, e.Id.ToString()))
                .ToList();
        }

    }
}
