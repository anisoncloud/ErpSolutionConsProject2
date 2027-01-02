using System.Security.Claims;
using Erp.Core.Identity;
using Erp.Core.Security;
using Erp.Infrastructure.Data;
using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Security;
using Erp.Infrastructure.Seed;
using Erp.Modules.Accounting.Security;
using Erp.Modules.HRM.DTOs;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.MappingDto;
using Erp.Modules.HRM.Services;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.Sales.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Erp.Infrastructure.Tests
{
    /// <summary>
    /// The real UserManager, RoleManager, seeder and service on EF's in-memory database, one database per test.
    /// The in-memory provider has no transactions or unique indexes, so those are not covered here.
    /// </summary>
    public class UserAdministrationTests : IDisposable
    {
        private readonly ServiceProvider _root;
        private readonly AsyncServiceScope _scope;
        private readonly int _cashierEmployee, _managerEmployee, _leftEmployee;
        private Guid _adminId;

        public UserAdministrationTests()
        {
            var services = new ServiceCollection();
            var name = Guid.NewGuid().ToString();
            services.AddLogging();
            services.AddDataProtection();
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(name)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.AddIdentityCore<ApplicationUser>(o =>
                {
                    o.Password.RequiredLength = 8; o.Password.RequireDigit = true; o.Password.RequireUppercase = true;
                    o.Password.RequireLowercase = true; o.Password.RequireNonAlphanumeric = false; o.User.RequireUniqueEmail = true;
                })
                .AddRoles<ApplicationRole>()
                .AddEntityFrameworkStores<AppDbContext>()
                .AddDefaultTokenProviders();
            services.AddScoped<ISecurityLog, SecurityLog>();
            services.AddScoped<IUserAdministrationService, UserAdministrationService>();
            _root = services.BuildServiceProvider();
            _scope = _root.CreateAsyncScope();

            var db = Get<AppDbContext>();
            var company = new Company { Name = "Acme" };
            var dept = new Department { Name = "Shop" };
            var desig = new Designation { Title = "Clerk" };
            Employee E(string code, string name, bool active = true) => new()
            {
                EmployeeCode = code, FullName = name, Email = $"{code.ToLowerInvariant()}@acme.test", Company = company, Department = dept,
                Designation = desig, IsActive = active
            };
            var cashier = E("E001", "Rina Cashier");
            var manager = E("E002", "Karim Manager");
            var left = E("E003", "Gone Person", active: false);
            db.AddRange(company, dept, desig, cashier, manager, left);
            db.SaveChanges();
            (_cashierEmployee, _managerEmployee, _leftEmployee) = (cashier.Id, manager.Id, left.Id);

            IdentitySeeder.SeedAsync(_scope.ServiceProvider).GetAwaiter().GetResult();
            _adminId = Users.FindByEmailAsync("admin@erp.com").GetAwaiter().GetResult()!.Id;
        }

        public void Dispose()
        {
            _scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _root.Dispose();
        }

        private T Get<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
        private IUserAdministrationService Admin => Get<IUserAdministrationService>();
        private UserManager<ApplicationUser> Users => Get<UserManager<ApplicationUser>>();
        private RoleManager<ApplicationRole> Roles => Get<RoleManager<ApplicationRole>>();
        private ActorInfo AsAdmin => new(_adminId, "admin@erp.com", "127.0.0.1");

        private static async Task Refused(Func<Task> action, string contains)
        {
            var ex = await Assert.ThrowsAsync<UserAdminException>(action);
            Assert.Contains(contains, ex.Message);
        }

        private async Task<Guid> RoleIdAsync(string name) => (await Roles.FindByNameAsync(name))!.Id;

        private async Task<HashSet<string>> PermissionsOfAsync(string role) =>
            (await Roles.GetClaimsAsync((await Roles.FindByNameAsync(role))!)).Where(c => c.Type == PermissionCatalog.ClaimType)
                .Select(c => c.Value).ToHashSet();

        // ------------------------------------------------------------ catalog and standard roles

        [Fact]
        public void The_catalog_lists_every_module_permission_once()
        {
            var expected = AccountingPermissions.All.Concat(PurchaseInventoryPermissions.All).Concat(SalesPermissions.All).Concat(AdminPermissions.All)
                .Concat(Erp.Modules.Construction.Security.ConstructionPermissions.All)
                .Concat(Erp.Modules.Stakeholders.Security.StakeholderPermissions.All).Concat(SectionPermissions.All).ToList();
            Assert.Equal(expected.Count, PermissionCatalog.All.Count);
            Assert.Equal(expected.OrderBy(x => x), PermissionCatalog.All.Select(p => p.Name).OrderBy(x => x));
            Assert.All(PermissionCatalog.All, p => Assert.False(string.IsNullOrWhiteSpace(p.Label)));
            Assert.Equal("POS", PermissionCatalog.Find(SalesPermissions.PosSell)!.Module);
            Assert.Equal("Construction", PermissionCatalog.Find(Erp.Modules.Construction.Security.ConstructionPermissions.ProjectManage)!.Module);
        }

        [Fact]
        public void Standard_roles_use_known_permissions_and_only_admin_may_self_approve()
        {
            foreach (var role in StandardRoles.All)
            {
                Assert.All(role.Permissions, p => Assert.True(PermissionCatalog.IsKnown(p), $"{role.Name}: {p}"));
                if (role.Name != StandardRoles.Admin)
                    Assert.DoesNotContain(role.Permissions, p => PermissionCatalog.SelfApproval.Contains(p));
            }
            var admin = StandardRoles.Find(StandardRoles.Admin)!.Permissions;
            Assert.Contains(AccountingPermissions.VoucherSelfApprove, admin);   // as Accounting seeds it, so a lone admin can post
            Assert.DoesNotContain(PurchaseInventoryPermissions.SelfApprove, admin);
            Assert.DoesNotContain(SalesPermissions.SelfApprove, admin);
            Assert.Contains(AdminPermissions.UserManage, admin);
            Assert.DoesNotContain(StandardRoles.Find("Auditor")!.Permissions, p => !p.EndsWith(".View"));
            // Construction: the engineer enters and cannot post; the project manager posts, which needs Accounting's Voucher.Create.
            var engineer = StandardRoles.Find("Site Engineer")!.Permissions;
            Assert.Contains(Erp.Modules.Construction.Security.ConstructionPermissions.ExpenseManage, engineer);
            Assert.DoesNotContain(engineer, p => p.EndsWith(".Post", StringComparison.Ordinal));
            var manager = StandardRoles.Find("Project Manager")!.Permissions;
            Assert.Contains(Erp.Modules.Construction.Security.ConstructionPermissions.SalaryPost, manager);
            Assert.Contains(AccountingPermissions.VoucherCreate, manager);
            // A stakeholder cannot send in deposits for now, and the construction viewer only looks.
            Assert.Equal(new[] { Erp.Modules.Stakeholders.Security.StakeholderPermissions.PortalOwn }, StandardRoles.Find("Stakeholder")!.Permissions);
            Assert.Equal(new[] { "CON.Report.View", "CON.Expense.View" }, StandardRoles.Find("Construction Viewer")!.Permissions);
            // CRM and Projects are opened on purpose only.
            Assert.Equal(new[] { "Admin" }, StandardRoles.All.Where(r => r.Permissions.Intersect(SectionPermissions.All).Any()).Select(r => r.Name));
        }

        // ------------------------------------------------------------------------------ seeder

        [Fact]
        public async Task The_seeder_creates_the_roles_and_a_first_admin_who_must_change_the_password()
        {
            foreach (var r in StandardRoles.All) Assert.True(await Roles.RoleExistsAsync(r.Name), r.Name);
            Assert.True((await Roles.FindByNameAsync(StandardRoles.Admin))!.IsSystem);
            Assert.Equal(StandardRoles.Find("Cashier")!.Permissions.ToHashSet(), await PermissionsOfAsync("Cashier"));
            var admin = (await Users.FindByIdAsync(_adminId.ToString()))!;
            Assert.True(admin.MustChangePassword);
            Assert.True(await Users.IsInRoleAsync(admin, StandardRoles.Admin));
        }

        [Fact]
        public async Task The_seeder_keeps_an_administrators_changes_but_fills_an_empty_role()
        {
            await Admin.UpdateRoleAsync(await RoleIdAsync("Cashier"), "Cashier", null, new[] { SalesPermissions.PosSell }, AsAdmin);
            var storekeeper = (await Roles.FindByNameAsync("Storekeeper"))!;
            foreach (var c in (await Roles.GetClaimsAsync(storekeeper)).ToList()) await Roles.RemoveClaimAsync(storekeeper, c);

            await IdentitySeeder.SeedAsync(_scope.ServiceProvider);

            Assert.Equal(new HashSet<string> { SalesPermissions.PosSell }, await PermissionsOfAsync("Cashier"));
            Assert.Equal(StandardRoles.Find("Storekeeper")!.Permissions.ToHashSet(), await PermissionsOfAsync("Storekeeper"));
        }

        // ---------------------------------------------------------------------------- users

        [Fact]
        public async Task A_login_is_created_from_an_employee_with_a_temporary_password()
        {
            var result = await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, new[] { "Cashier" }, AsAdmin);

            var user = (await Users.FindByIdAsync(result.UserId.ToString()))!;
            Assert.True(user.MustChangePassword);
            Assert.Equal("Rina Cashier", user.FullName);
            Assert.Equal("E001", user.EmployeeCode);
            Assert.True(await Users.CheckPasswordAsync(user, result.Password));
            Assert.Equal(new[] { "Cashier" }, await Users.GetRolesAsync(user));
            Assert.Equal(result.UserId, Get<AppDbContext>().Set<Employee>().Single(e => e.Id == _cashierEmployee).UserId);

            var details = (await Admin.GetUserAsync(result.UserId))!;
            Assert.Equal("E001", details.Employee!.Code);
            Assert.Contains(SalesPermissions.PosSell, details.Permissions);
            Assert.DoesNotContain(await Admin.EmployeesWithoutLoginAsync(), e => e.Id == _cashierEmployee);
            Assert.Contains(Get<AppDbContext>().Set<SecurityEvent>(), e => e.Type == SecurityEventTypes.UserCreated && e.TargetUser == "rina@acme.test");
        }

        [Fact]
        public async Task An_employee_gets_one_login_and_an_inactive_employee_none()
        {
            await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, Array.Empty<string>(), AsAdmin);
            await Refused(() => Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina2@acme.test", null, Array.Empty<string>(), AsAdmin), "already has a login");
            await Refused(() => Admin.CreateFromEmployeeAsync(_leftEmployee, "gone@acme.test", null, Array.Empty<string>(), AsAdmin), "inactive");
            await Refused(() => Admin.CreateFromEmployeeAsync(_managerEmployee, "k@acme.test", null, new[] { "No Such Role" }, AsAdmin), "Unknown role");
            await Refused(() => Admin.CreateFromEmployeeAsync(_managerEmployee, "k@acme.test", "weak", Array.Empty<string>(), AsAdmin), "Passwords must");
        }

        [Fact]
        public async Task The_last_admin_is_protected_and_nobody_disables_themselves()
        {
            await Refused(() => Admin.SetActiveAsync(_adminId, false, AsAdmin), "your own login");
            await Refused(() => Admin.SetRolesAsync(_adminId, Array.Empty<string>(), AsAdmin), "from yourself");

            // Another user cannot take Admin away from the only Admin either.
            var other = await Admin.CreateFromEmployeeAsync(_managerEmployee, "karim@acme.test", null, Array.Empty<string>(), AsAdmin);
            var asOther = new ActorInfo(other.UserId, "karim@acme.test", null);
            await Refused(() => Admin.SetRolesAsync(_adminId, Array.Empty<string>(), asOther), "keep the Admin role");
            await Refused(() => Admin.SetActiveAsync(_adminId, false, asOther), "last active Admin");

            // With a second Admin, the first can go.
            await Admin.SetRolesAsync(other.UserId, new[] { StandardRoles.Admin }, AsAdmin);
            await Admin.SetActiveAsync(_adminId, false, asOther);
            Assert.False((await Users.FindByIdAsync(_adminId.ToString()))!.IsActive);
        }

        [Fact]
        public async Task Disabling_a_user_renews_the_security_stamp_and_is_logged()
        {
            var user = await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, Array.Empty<string>(), AsAdmin);
            var before = (await Users.FindByIdAsync(user.UserId.ToString()))!.SecurityStamp;
            await Admin.SetActiveAsync(user.UserId, false, AsAdmin);
            var after = (await Users.FindByIdAsync(user.UserId.ToString()))!;
            Assert.False(after.IsActive);
            Assert.NotEqual(before, after.SecurityStamp);
            Assert.Contains(Get<AppDbContext>().Set<SecurityEvent>(), e => e.Type == SecurityEventTypes.UserDisabled && e.Actor == "admin@erp.com");
            Assert.Contains(await Admin.ListUsersAsync(null, UserStatus.Disabled), u => u.Id == user.UserId);
        }

        [Fact]
        public async Task A_password_reset_gives_a_temporary_password_and_unlocks()
        {
            var created = await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, Array.Empty<string>(), AsAdmin);
            var user = (await Users.FindByIdAsync(created.UserId.ToString()))!;
            user.MustChangePassword = false;
            await Users.UpdateAsync(user);
            await Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10));

            var reset = await Admin.ResetPasswordAsync(created.UserId, null, AsAdmin);

            user = (await Users.FindByIdAsync(created.UserId.ToString()))!;
            Assert.True(user.MustChangePassword);
            Assert.False(await Users.IsLockedOutAsync(user));
            Assert.True(await Users.CheckPasswordAsync(user, reset.Password));
            Assert.False(await Users.CheckPasswordAsync(user, created.Password));
        }

        [Fact]
        public async Task Risky_combinations_of_duties_are_reported_but_allowed()
        {
            var user = await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, Array.Empty<string>(), AsAdmin);
            var conflicts = await Admin.SetRolesAsync(user.UserId, new[] { "Cashier", "POS Supervisor" }, AsAdmin);
            Assert.Contains(conflicts, c => c.Contains("refund"));
            Assert.Equal(new[] { "Cashier", "POS Supervisor" }, (await Users.GetRolesAsync((await Users.FindByIdAsync(user.UserId.ToString()))!)).OrderBy(r => r));
            Assert.Empty(await Admin.SetRolesAsync(_adminId, new[] { StandardRoles.Admin }, AsAdmin));   // Admin holds everything by design
        }

        // ---------------------------------------------------------------------------- roles

        [Fact]
        public async Task A_role_change_reaches_its_users_and_is_logged()
        {
            var user = await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, new[] { "Cashier" }, AsAdmin);
            var before = (await Users.FindByIdAsync(user.UserId.ToString()))!.SecurityStamp;

            await Admin.UpdateRoleAsync(await RoleIdAsync("Cashier"), "Cashier", "Till staff",
                new[] { SalesPermissions.PosSell, SalesPermissions.PosSessionManage }, AsAdmin);

            Assert.NotEqual(before, (await Users.FindByIdAsync(user.UserId.ToString()))!.SecurityStamp);
            Assert.DoesNotContain(SalesPermissions.PosCustomerCreate, (await Admin.GetUserAsync(user.UserId))!.Permissions);
            var logged = Get<AppDbContext>().Set<SecurityEvent>().Single(e => e.Type == SecurityEventTypes.RoleUpdated);
            Assert.Contains(SalesPermissions.PosCustomerCreate, logged.Details);
        }

        [Fact]
        public async Task Role_rules()
        {
            await Refused(() => Admin.CreateRoleAsync("Night shift", null, new[] { "Nope.Nothing" }, AsAdmin), "Unknown permission");
            await Refused(() => Admin.CreateRoleAsync("Cashier", null, Array.Empty<string>(), AsAdmin), "already exists");
            await Refused(async () => await Admin.UpdateRoleAsync(await RoleIdAsync("Cashier"), "Till", null, Array.Empty<string>(), AsAdmin), "keeps its name");
            await Refused(async () => await Admin.DeleteRoleAsync(await RoleIdAsync("Cashier"), AsAdmin), "standard role");
            await Refused(async () => await Admin.DeleteRoleAsync(await RoleIdAsync(StandardRoles.Admin), AsAdmin), "standard role");

            // Admin's permissions are fixed: only the description changes.
            var adminBefore = await PermissionsOfAsync(StandardRoles.Admin);
            await Admin.UpdateRoleAsync(await RoleIdAsync(StandardRoles.Admin), "Boss", "Everything", Array.Empty<string>(), AsAdmin);
            var adminRole = (await Roles.FindByNameAsync(StandardRoles.Admin))!;
            Assert.Equal("Everything", adminRole.Description);
            Assert.Equal(adminBefore, await PermissionsOfAsync(StandardRoles.Admin));

            // A role of one's own: renamed, then deleted once nobody has it.
            var id = await Admin.CreateRoleAsync("Night shift", "Late cashier", new[] { SalesPermissions.PosSell }, AsAdmin);
            await Admin.UpdateRoleAsync(id, "Late shift", null, new[] { SalesPermissions.PosSell }, AsAdmin);
            var user = await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, new[] { "Late shift" }, AsAdmin);
            await Refused(() => Admin.DeleteRoleAsync(id, AsAdmin), "Users still have");
            await Admin.SetRolesAsync(user.UserId, Array.Empty<string>(), AsAdmin);
            await Admin.DeleteRoleAsync(id, AsAdmin);
            Assert.False(await Roles.RoleExistsAsync("Late shift"));
        }

        private async Task<(bool Success, string? Error)> EditAsync(int id, Action<EmployeeUpdateDto> change)
        {
            var e = await Get<AppDbContext>().Set<Employee>().AsNoTracking().FirstAsync(x => x.Id == id);
            var dto = e.ToEditViewModel().ToUpdateDto("admin@erp.com");
            change(dto);
            return await new EmployeeService(new UnitOfWork(Get<AppDbContext>())).UpdateEmployeeAsync(dto);
        }

        [Fact]
        public async Task Editing_an_employee_updates_their_login_and_the_sign_in_name_only_when_the_email_changed()
        {
            var user = await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina.login@acme.test", null, new[] { "Cashier" }, AsAdmin);

            Assert.True((await EditAsync(_cashierEmployee, d => { d.FullName = "Rina Begum"; d.EmpManagerId = _managerEmployee; })).Success);
            await Admin.SyncWithEmployeeAsync(_cashierEmployee, false, AsAdmin);
            var login = (await Users.FindByIdAsync(user.UserId.ToString()))!;
            Assert.Equal(("Rina Begum", "rina.login@acme.test"), (login.FullName, login.Email));

            Assert.True((await EditAsync(_cashierEmployee, d => d.Email = "rina.new@acme.test")).Success);
            await Admin.SyncWithEmployeeAsync(_cashierEmployee, true, AsAdmin);
            Assert.Equal(user.UserId, (await Users.FindByNameAsync("rina.new@acme.test"))!.Id);
            Assert.Contains(Get<AppDbContext>().Set<SecurityEvent>(), e => e.Type == SecurityEventTypes.EmailChanged);

            Assert.True((await EditAsync(_cashierEmployee, d => d.Email = "admin@erp.com")).Success);
            await Assert.ThrowsAsync<UserAdminException>(() => Admin.SyncWithEmployeeAsync(_cashierEmployee, true, AsAdmin));
        }

        [Fact]
        public async Task Wrong_employee_changes_are_refused()
        {
            Assert.Contains("code already exists", (await EditAsync(_cashierEmployee, d => d.EmployeeCode = "E002")).Error);
            Assert.Contains("own manager", (await EditAsync(_cashierEmployee, d => d.EmpManagerId = _cashierEmployee)).Error);
            Assert.Contains("inactive", (await EditAsync(_cashierEmployee, d => d.EmpManagerId = _leftEmployee)).Error);
            Assert.Contains("department does not exist", (await EditAsync(_cashierEmployee, d => d.DepartmentId = 999)).Error);
            Assert.True((await EditAsync(_cashierEmployee, d => d.EmpManagerId = _managerEmployee)).Success);
            Assert.Contains("reports to this employee", (await EditAsync(_managerEmployee, d => d.EmpManagerId = _cashierEmployee)).Error);

            var db = Get<AppDbContext>();
            (await db.Set<Department>().FirstAsync()).HeadEmployeeId = _managerEmployee;
            await db.SaveChangesAsync();
            Assert.Contains("head of Shop", (await EditAsync(_managerEmployee, d => d.IsActive = false)).Error);
        }

        [Fact]
        public async Task Making_the_editor_or_the_last_admin_inactive_is_refused()
        {
            var user = await Admin.CreateFromEmployeeAsync(_managerEmployee, "karim@acme.test", null, new[] { StandardRoles.Admin }, AsAdmin);
            Assert.True((await EditAsync(_managerEmployee, d => d.IsActive = false)).Success);
            await Refused(() => Admin.SyncWithEmployeeAsync(_managerEmployee, false, new ActorInfo(user.UserId, "karim@acme.test", null)), "yourself");
            await Admin.SyncWithEmployeeAsync(_managerEmployee, false, AsAdmin);   // another Admin remains
            await Admin.SetActiveAsync(_adminId, false, new ActorInfo(user.UserId, "karim@acme.test", null));
            await Refused(() => Admin.SyncWithEmployeeAsync(_managerEmployee, false, AsAdmin), "last active Admin");
        }

        [Fact]
        public void A_generated_password_meets_the_policy()
        {
            for (var i = 0; i < 50; i++)
            {
                var p = UserAdministrationService.GeneratePassword();
                Assert.True(p.Length >= 8 && p.Any(char.IsDigit) && p.Any(char.IsUpper) && p.Any(char.IsLower), p);
            }
        }

        // ------------------------------------------------------------ stakeholders

        private async Task<int> StakeholderAsync(string name)
        {
            var s = Erp.Modules.Stakeholders.Entities.Stakeholder.Create("STK-" + name, new(name, null, null, null, null, null, null, null, null, null), "t");
            Get<AppDbContext>().Add(s);
            await Get<AppDbContext>().SaveChangesAsync();
            return s.Id;
        }

        [Fact]
        public async Task An_outside_stakeholder_gets_a_login_with_only_the_stakeholder_role()
        {
            var id = await StakeholderAsync("Mina");
            var login = await Admin.CreateForStakeholderAsync(id, "mina@out.test", null, AsAdmin);
            var details = (await Admin.GetUserAsync(login.UserId))!;
            Assert.Equal(new[] { "Stakeholder" }, details.Roles);
            Assert.Equal(new[] { Erp.Modules.Stakeholders.Security.StakeholderPermissions.PortalOwn }, details.Permissions);
            Assert.True(details.MustChangePassword);
            await Refused(() => Admin.CreateForStakeholderAsync(id, "again@out.test", null, AsAdmin), "already has a login");
            await Refused(() => Admin.UnlinkStakeholderAsync(id, AsAdmin), "Disable it");   // an outside login never comes loose from its record
        }

        [Fact]
        public async Task Only_an_employees_login_can_be_linked_and_it_keeps_its_other_roles()
        {
            var id = await StakeholderAsync("Rina");
            await Refused(() => Admin.LinkStakeholderAsync(id, _adminId, AsAdmin), "Only an employee's login");
            var user = (await Admin.CreateFromEmployeeAsync(_cashierEmployee, "rina@acme.test", null, new[] { "Employee", "Cashier" }, AsAdmin)).UserId;
            Assert.Contains(await Admin.EmployeeLoginsForStakeholderAsync(), u => u.Id == user);
            await Admin.LinkStakeholderAsync(id, user, AsAdmin);
            Assert.Equal(new[] { "Cashier", "Employee", "Stakeholder" }, (await Admin.GetUserAsync(user))!.Roles);
            Assert.DoesNotContain(await Admin.EmployeeLoginsForStakeholderAsync(), u => u.Id == user);
            await Refused(async () => await Admin.LinkStakeholderAsync(await StakeholderAsync("Other"), user, AsAdmin), "another stakeholder");
            await Admin.UnlinkStakeholderAsync(id, AsAdmin);
            Assert.Equal(new[] { "Cashier", "Employee" }, (await Admin.GetUserAsync(user))!.Roles);
        }
    }
}
