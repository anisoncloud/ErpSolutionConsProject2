using System.Security.Claims;
using System.Security.Cryptography;
using Erp.Core.Identity;
using Erp.Infrastructure.Data;
using Erp.Infrastructure.Security;
using Erp.Modules.HRM.Entities;
using Erp.Modules.Stakeholders.Entities;
using Erp.Modules.Stakeholders.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Identity
{
    public interface IUserAdministrationService
    {
        Task<List<UserListItem>> ListUsersAsync(string? term, string? status);
        Task<UserDetails?> GetUserAsync(Guid id);
        Task<List<EmployeeLink>> EmployeesWithoutLoginAsync(string? term = null);
        Task<PasswordResult> CreateFromEmployeeAsync(int employeeId, string email, string? password, IEnumerable<string> roles, ActorInfo actor);
        /// <summary>Returns the separation-of-duties warnings the user now has.</summary>
        Task<IReadOnlyList<string>> SetRolesAsync(Guid userId, IEnumerable<string> roles, ActorInfo actor);
        Task SetActiveAsync(Guid userId, bool active, ActorInfo actor);
        /// <summary>Brings the login in line with its edited employee: name, code, department and company, and the
        /// sign-in name when the employee's email was changed (a login may have had a different email on purpose).
        /// Refuses when the employee was made inactive and that would shut out the editor or the last Admin.</summary>
        Task SyncWithEmployeeAsync(int employeeId, bool changeSignInName, ActorInfo actor);
        /// <summary>A login for an outside stakeholder, with the Stakeholder role only.</summary>
        Task<PasswordResult> CreateForStakeholderAsync(int stakeholderId, string email, string? password, ActorInfo actor);
        /// <summary>Employees' logins that no stakeholder record uses yet: for an employee who is also a stakeholder.</summary>
        Task<List<UserListItem>> EmployeeLoginsForStakeholderAsync();
        /// <summary>Lets an employee's existing login see their own stakeholder record; their other roles stay.</summary>
        Task LinkStakeholderAsync(int stakeholderId, Guid userId, ActorInfo actor);
        /// <summary>Takes a wrong link away. Only an employee's login: an outside login is disabled instead, as it exists for the record.</summary>
        Task UnlinkStakeholderAsync(int stakeholderId, ActorInfo actor);
        Task UnlockAsync(Guid userId, ActorInfo actor);
        Task<PasswordResult> ResetPasswordAsync(Guid userId, string? password, ActorInfo actor);

        Task<List<RoleListItem>> ListRolesAsync();
        Task<RoleDetails?> GetRoleAsync(Guid id);
        Task<Guid> CreateRoleAsync(string name, string? description, IEnumerable<string> permissions, ActorInfo actor);
        Task UpdateRoleAsync(Guid id, string name, string? description, IEnumerable<string> permissions, ActorInfo actor);
        Task DeleteRoleAsync(Guid id, ActorInfo actor);
    }

    public class UserAdministrationService : IUserAdministrationService
    {
        private const string ClaimType = PermissionCatalog.ClaimType;
        private readonly UserManager<ApplicationUser> _users;
        private readonly RoleManager<ApplicationRole> _roles;
        private readonly AppDbContext _db;
        private readonly ISecurityLog _log;

        public UserAdministrationService(UserManager<ApplicationUser> users, RoleManager<ApplicationRole> roles, AppDbContext db, ISecurityLog log)
        {
            _users = users;
            _roles = roles;
            _db = db;
            _log = log;
        }

        // ------------------------------------------------------------------ users

        private async Task<Dictionary<Guid, List<string>>> RoleNamesByUserAsync()
        {
            var rows = await (from ur in _db.Set<IdentityUserRole<Guid>>()
                              join r in _db.Set<ApplicationRole>() on ur.RoleId equals r.Id
                              select new { ur.UserId, r.Name }).AsNoTracking().ToListAsync();
            return rows.GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Name!).OrderBy(n => n).ToList());
        }

        private async Task<Dictionary<Guid, Employee>> EmployeesByUserAsync() =>
            (await _db.Set<Employee>().AsNoTracking().Include(e => e.Department).Include(e => e.Designation)
                .Where(e => e.UserId != null).ToListAsync())
            .GroupBy(e => e.UserId!.Value).ToDictionary(g => g.Key, g => g.First());

        private static bool Locked(ApplicationUser u) => u.LockoutEnd is { } end && end > DateTimeOffset.UtcNow;

        private static void Fill(UserListItem item, ApplicationUser u, List<string>? roles, Employee? employee)
        {
            item.Id = u.Id; item.FullName = u.FullName; item.Email = u.Email ?? u.UserName ?? "";
            item.EmployeeCode = employee?.EmployeeCode ?? (string.IsNullOrEmpty(u.EmployeeCode) ? null : u.EmployeeCode);
            item.Roles = roles ?? new(); item.IsActive = u.IsActive; item.IsLocked = Locked(u);
            item.EmployeeActive = employee is null ? null : employee.IsActive && !employee.IsDeleted;
            item.MustChangePassword = u.MustChangePassword; item.LastSignInAt = u.LastSignInAt;
        }

        public async Task<List<UserListItem>> ListUsersAsync(string? term, string? status)
        {
            var q = _db.Set<ApplicationUser>().AsNoTracking().Where(u => !u.IsDeleted);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(u => u.FullName.Contains(t) || (u.Email != null && u.Email.Contains(t)) || u.EmployeeCode.Contains(t));
            }
            var users = await q.OrderBy(u => u.FullName).ThenBy(u => u.Email).Take(1000).ToListAsync();
            var roles = await RoleNamesByUserAsync();
            var employees = await EmployeesByUserAsync();
            var list = users.Select(u =>
            {
                var item = new UserListItem();
                Fill(item, u, roles.GetValueOrDefault(u.Id), employees.GetValueOrDefault(u.Id));
                return item;
            }).ToList();
            return status switch
            {
                UserStatus.Active => list.Where(u => u.CanSignIn).ToList(),
                UserStatus.Disabled => list.Where(u => !u.IsActive).ToList(),
                UserStatus.Locked => list.Where(u => u.IsLocked).ToList(),
                UserStatus.EmployeeInactive => list.Where(u => u.EmployeeActive == false).ToList(),
                UserStatus.MustChangePassword => list.Where(u => u.MustChangePassword).ToList(),
                _ => list
            };
        }

        private async Task<List<string>> PermissionsOfRolesAsync(IEnumerable<string> roleNames)
        {
            var names = roleNames.Select(n => n.ToUpperInvariant()).ToList();
            return await (from r in _db.Set<ApplicationRole>()
                          join c in _db.Set<IdentityRoleClaim<Guid>>() on r.Id equals c.RoleId
                          where names.Contains(r.NormalizedName!) && c.ClaimType == ClaimType
                          select c.ClaimValue!).Distinct().ToListAsync();
        }

        public async Task<UserDetails?> GetUserAsync(Guid id)
        {
            var u = await _db.Set<ApplicationUser>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (u is null) return null;
            var roles = (await RoleNamesByUserAsync()).GetValueOrDefault(u.Id) ?? new();
            var employee = (await EmployeesByUserAsync()).GetValueOrDefault(u.Id);
            var details = new UserDetails
            {
                Employee = employee is null ? null : Link(employee), LockoutEnd = u.LockoutEnd, FailedAttempts = u.AccessFailedCount,
                CreatedAt = u.CreatedAt, CreatedBy = u.CreatedBy
            };
            Fill(details, u, roles, employee);
            details.Permissions = (await PermissionsOfRolesAsync(roles)).OrderBy(p => p).ToList();
            if (!roles.Contains(StandardRoles.Admin, StringComparer.OrdinalIgnoreCase))
                details.Conflicts = SeparationOfDuties.Check(details.Permissions).ToList();
            return details;
        }

        private static EmployeeLink Link(Employee e) => new()
        {
            Id = e.Id, Code = e.EmployeeCode, Name = e.FullName, Email = e.Email, Department = e.Department?.Name,
            Designation = e.Designation?.Title, IsActive = e.IsActive && !e.IsDeleted
        };

        public async Task<List<EmployeeLink>> EmployeesWithoutLoginAsync(string? term = null)
        {
            var q = _db.Set<Employee>().AsNoTracking().Include(e => e.Department).Include(e => e.Designation)
                .Where(e => e.UserId == null && e.IsActive && !e.IsDeleted);
            if (!string.IsNullOrWhiteSpace(term))
            {
                var t = term.Trim();
                q = q.Where(e => e.FullName.Contains(t) || e.EmployeeCode.Contains(t) || e.Email.Contains(t));
            }
            return (await q.OrderBy(e => e.FullName).Take(500).ToListAsync()).Select(Link).ToList();
        }

        private async Task<ApplicationUser> UserAsync(Guid id)
        {
            var u = await _users.FindByIdAsync(id.ToString());
            if (u is null || u.IsDeleted) throw new UserAdminException("The user was not found.");
            return u;
        }

        private static void Check(IdentityResult result)
        {
            if (!result.Succeeded) throw new UserAdminException(string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        private async Task<List<string>> KnownRolesAsync(IEnumerable<string> roles)
        {
            var wanted = roles.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var existing = await _roles.Roles.Select(r => r.Name!).ToListAsync();
            var unknown = wanted.Where(w => !existing.Contains(w, StringComparer.OrdinalIgnoreCase)).ToList();
            if (unknown.Count > 0) throw new UserAdminException($"Unknown role: {string.Join(", ", unknown)}.");
            return existing.Where(e => wanted.Contains(e, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Active Admin users other than <paramref name="except"/>.</summary>
        private async Task<int> OtherActiveAdminsAsync(Guid except) =>
            (await _users.GetUsersInRoleAsync(StandardRoles.Admin)).Count(u => u.Id != except && u.IsActive && !u.IsDeleted);

        /// <summary>A password the policy accepts: 14 characters with upper and lower case letters and digits.</summary>
        public static string GeneratePassword()
        {
            const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnpqrstuvwxyz", digits = "23456789";
            const string all = upper + lower + digits;
            var chars = new List<char> { Pick(upper), Pick(lower), Pick(digits) };
            while (chars.Count < 14) chars.Add(Pick(all));
            return new string(chars.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray());
            static char Pick(string s) => s[RandomNumberGenerator.GetInt32(s.Length)];
        }

        public async Task<PasswordResult> CreateFromEmployeeAsync(int employeeId, string email, string? password, IEnumerable<string> roles, ActorInfo actor)
        {
            var employee = await _db.Set<Employee>().FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted)
                           ?? throw new UserAdminException("Choose an employee.");
            if (!employee.IsActive) throw new UserAdminException("This employee is inactive.");
            if (employee.UserId is not null) throw new UserAdminException($"{employee.FullName} already has a login.");
            email = (email ?? "").Trim();
            if (email.Length == 0) throw new UserAdminException("The email is required: it is the sign-in name.");
            var roleNames = await KnownRolesAsync(roles);
            password = string.IsNullOrWhiteSpace(password) ? GeneratePassword() : password;

            var user = new ApplicationUser
            {
                UserName = email, Email = email, EmailConfirmed = true, FullName = employee.FullName, EmployeeCode = employee.EmployeeCode,
                DepartmentId = employee.DepartmentId, CompanyId = employee.CompanyId, IsActive = true, MustChangePassword = true,
                CreatedAt = DateTime.UtcNow, CreatedBy = actor.Name
            };
            await InTransactionAsync(async () =>
            {
                Check(await _users.CreateAsync(user, password));
                if (roleNames.Count > 0) Check(await _users.AddToRolesAsync(user, roleNames));
                employee.UserId = user.Id;
                employee.UpdatedBy = actor.Name;
                employee.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            });
            await _log.WriteAsync(SecurityEventTypes.UserCreated, actor.Name, email, null,
                $"For employee {employee.EmployeeCode} {employee.FullName}. Roles: {(roleNames.Count == 0 ? "none" : string.Join(", ", roleNames))}.", actor.Ip);
            return new PasswordResult(user.Id, password);
        }

        private async Task<Stakeholder> StakeholderAsync(int id) =>
            await _db.Set<Stakeholder>().FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted) ?? throw new UserAdminException("The stakeholder was not found.");

        public async Task<PasswordResult> CreateForStakeholderAsync(int stakeholderId, string email, string? password, ActorInfo actor)
        {
            var s = await StakeholderAsync(stakeholderId);
            if (!s.IsActive) throw new UserAdminException("This stakeholder is inactive.");
            if (s.UserId is not null) throw new UserAdminException($"{s.Name} already has a login.");
            email = (email ?? "").Trim();
            if (email.Length == 0) throw new UserAdminException("The email is required: it is the sign-in name.");
            password = string.IsNullOrWhiteSpace(password) ? GeneratePassword() : password;
            var user = new ApplicationUser
            {
                UserName = email, Email = email, EmailConfirmed = true, FullName = s.Name, IsActive = true, MustChangePassword = true,
                CreatedAt = DateTime.UtcNow, CreatedBy = actor.Name
            };
            await InTransactionAsync(async () =>
            {
                Check(await _users.CreateAsync(user, password));
                Check(await _users.AddToRoleAsync(user, StakeholderPermissions.PortalRole));
                s.LinkUser(user.Id, actor.Name);
                await _db.SaveChangesAsync();
            });
            await _log.WriteAsync(SecurityEventTypes.UserCreated, actor.Name, email, null, $"For stakeholder {s.Code} {s.Name}.", actor.Ip);
            return new PasswordResult(user.Id, password);
        }

        public async Task<List<UserListItem>> EmployeeLoginsForStakeholderAsync()
        {
            var taken = await _db.Set<Stakeholder>().Where(s => s.UserId != null).Select(s => s.UserId!.Value).ToListAsync();
            return (await ListUsersAsync(null, null)).Where(u => u.IsActive && u.EmployeeActive == true && !taken.Contains(u.Id)).ToList();
        }

        public async Task LinkStakeholderAsync(int stakeholderId, Guid userId, ActorInfo actor)
        {
            var s = await StakeholderAsync(stakeholderId);
            var user = await UserAsync(userId);
            if (s.UserId is not null) throw new UserAdminException($"{s.Name} already has a login.");
            if (!await _db.Set<Employee>().AnyAsync(e => e.UserId == userId && !e.IsDeleted))
                throw new UserAdminException("Only an employee's login can be linked. Create a new login for an outside person.");
            if (await _db.Set<Stakeholder>().AnyAsync(x => x.UserId == userId)) throw new UserAdminException("That login already belongs to another stakeholder.");
            await InTransactionAsync(async () =>
            {
                s.LinkUser(userId, actor.Name);
                await _db.SaveChangesAsync();
                if (!await _users.IsInRoleAsync(user, StakeholderPermissions.PortalRole)) Check(await _users.AddToRoleAsync(user, StakeholderPermissions.PortalRole));
                await _users.UpdateSecurityStampAsync(user);
            });
            await _log.WriteAsync(SecurityEventTypes.RolesChanged, actor.Name, user.Email, null, $"Linked to stakeholder {s.Code} {s.Name}.", actor.Ip);
        }

        public async Task UnlinkStakeholderAsync(int stakeholderId, ActorInfo actor)
        {
            var s = await StakeholderAsync(stakeholderId);
            if (s.UserId is not Guid userId) throw new UserAdminException($"{s.Name} has no login.");
            var user = await UserAsync(userId);
            if (!await _db.Set<Employee>().AnyAsync(e => e.UserId == userId && !e.IsDeleted))
                throw new UserAdminException("This login was made for the stakeholder. Disable it on its user page instead.");
            await InTransactionAsync(async () =>
            {
                s.UnlinkUser(actor.Name);
                await _db.SaveChangesAsync();
                if (await _users.IsInRoleAsync(user, StakeholderPermissions.PortalRole)) Check(await _users.RemoveFromRoleAsync(user, StakeholderPermissions.PortalRole));
                await _users.UpdateSecurityStampAsync(user);
            });
            await _log.WriteAsync(SecurityEventTypes.RolesChanged, actor.Name, user.Email, null, $"Unlinked from stakeholder {s.Code} {s.Name}.", actor.Ip);
        }

        private async Task InTransactionAsync(Func<Task> work)
        {
            if (!_db.Database.IsRelational()) { await work(); return; }
            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _db.Database.BeginTransactionAsync();
                await work();
                await tx.CommitAsync();
            });
        }

        public async Task<IReadOnlyList<string>> SetRolesAsync(Guid userId, IEnumerable<string> roles, ActorInfo actor)
        {
            var user = await UserAsync(userId);
            var wanted = await KnownRolesAsync(roles);
            var current = (await _users.GetRolesAsync(user)).ToList();
            var add = wanted.Where(r => !current.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
            var remove = current.Where(r => !wanted.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();

            if (remove.Contains(StandardRoles.Admin, StringComparer.OrdinalIgnoreCase))
            {
                if (user.Id == actor.Id) throw new UserAdminException("You cannot take the Admin role away from yourself.");
                if (await OtherActiveAdminsAsync(user.Id) == 0) throw new UserAdminException("At least one active user must keep the Admin role.");
            }
            if (add.Count > 0) Check(await _users.AddToRolesAsync(user, add));
            if (remove.Count > 0) Check(await _users.RemoveFromRolesAsync(user, remove));
            await _users.UpdateSecurityStampAsync(user);

            var conflicts = wanted.Contains(StandardRoles.Admin, StringComparer.OrdinalIgnoreCase)
                ? Array.Empty<string>()
                : SeparationOfDuties.Check(await PermissionsOfRolesAsync(wanted));
            if (add.Count > 0 || remove.Count > 0)
                await _log.WriteAsync(SecurityEventTypes.RolesChanged, actor.Name, user.Email, null,
                    $"Added: {(add.Count == 0 ? "none" : string.Join(", ", add))}. Removed: {(remove.Count == 0 ? "none" : string.Join(", ", remove))}."
                    + (conflicts.Count == 0 ? "" : $" Warnings accepted: {conflicts.Count}."), actor.Ip);
            return conflicts;
        }

        public async Task SetActiveAsync(Guid userId, bool active, ActorInfo actor)
        {
            var user = await UserAsync(userId);
            if (user.IsActive == active) return;
            if (!active)
            {
                if (user.Id == actor.Id) throw new UserAdminException("You cannot disable your own login.");
                if (await _users.IsInRoleAsync(user, StandardRoles.Admin) && await OtherActiveAdminsAsync(user.Id) == 0)
                    throw new UserAdminException("This is the last active Admin: give another user the Admin role first.");
            }
            user.IsActive = active;
            user.UpdatedAt = DateTime.UtcNow;
            user.UpdatedBy = actor.Name;
            Check(await _users.UpdateAsync(user));
            await _users.UpdateSecurityStampAsync(user);   // ends their open sessions at the next check
            await _log.WriteAsync(active ? SecurityEventTypes.UserEnabled : SecurityEventTypes.UserDisabled, actor.Name, user.Email, ip: actor.Ip);
        }

        public async Task SyncWithEmployeeAsync(int employeeId, bool changeSignInName, ActorInfo actor)
        {
            var employee = await _db.Set<Employee>().AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId)
                           ?? throw new UserAdminException("The employee was not found.");
            if (employee.UserId is not Guid userId) return;
            var user = await UserAsync(userId);
            if (!employee.IsActive)
            {
                if (user.Id == actor.Id) throw new UserAdminException("You cannot make yourself inactive: you could no longer sign in.");
                if (await _users.IsInRoleAsync(user, StandardRoles.Admin) && await OtherActiveAdminsAsync(user.Id) == 0)
                    throw new UserAdminException("This is the last active Admin: give another user the Admin role first.");
            }
            var oldEmail = user.Email;
            var emailChanged = changeSignInName && !string.Equals(oldEmail, employee.Email, StringComparison.OrdinalIgnoreCase);
            if (emailChanged) user.UserName = user.Email = employee.Email;
            user.FullName = employee.FullName;
            user.EmployeeCode = employee.EmployeeCode;
            user.DepartmentId = employee.DepartmentId;
            user.CompanyId = employee.CompanyId;
            user.UpdatedAt = DateTime.UtcNow;
            user.UpdatedBy = actor.Name;
            Check(await _users.UpdateAsync(user));
            if (emailChanged)
                await _log.WriteAsync(SecurityEventTypes.EmailChanged, actor.Name, user.Email, details: $"Sign-in name was {oldEmail}.", ip: actor.Ip);
        }

        public async Task UnlockAsync(Guid userId, ActorInfo actor)
        {
            var user = await UserAsync(userId);
            Check(await _users.SetLockoutEndDateAsync(user, null));
            Check(await _users.ResetAccessFailedCountAsync(user));
            await _log.WriteAsync(SecurityEventTypes.UserUnlocked, actor.Name, user.Email, ip: actor.Ip);
        }

        public async Task<PasswordResult> ResetPasswordAsync(Guid userId, string? password, ActorInfo actor)
        {
            var user = await UserAsync(userId);
            password = string.IsNullOrWhiteSpace(password) ? GeneratePassword() : password;
            var token = await _users.GeneratePasswordResetTokenAsync(user);
            Check(await _users.ResetPasswordAsync(user, token, password));   // also renews the security stamp
            user = await UserAsync(userId);
            user.MustChangePassword = true;
            user.UpdatedAt = DateTime.UtcNow;
            user.UpdatedBy = actor.Name;
            Check(await _users.UpdateAsync(user));
            Check(await _users.SetLockoutEndDateAsync(user, null));
            Check(await _users.ResetAccessFailedCountAsync(user));
            await _log.WriteAsync(SecurityEventTypes.PasswordReset, actor.Name, user.Email, details: "Temporary password given; must be changed at the next sign-in.", ip: actor.Ip);
            return new PasswordResult(user.Id, password);
        }

        // ------------------------------------------------------------------ roles

        public async Task<List<RoleListItem>> ListRolesAsync()
        {
            var roles = await _db.Set<ApplicationRole>().AsNoTracking().OrderBy(r => r.Name).ToListAsync();
            var users = await _db.Set<IdentityUserRole<Guid>>().AsNoTracking().GroupBy(x => x.RoleId)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var perms = await _db.Set<IdentityRoleClaim<Guid>>().AsNoTracking().Where(c => c.ClaimType == ClaimType).GroupBy(c => c.RoleId)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            return roles.Select(r => new RoleListItem
            {
                Id = r.Id, Name = r.Name!, Description = r.Description, IsSystem = r.IsSystem, IsStandard = StandardRoles.Find(r.Name!) is not null,
                UserCount = users.GetValueOrDefault(r.Id), PermissionCount = perms.GetValueOrDefault(r.Id)
            }).ToList();
        }

        public async Task<RoleDetails?> GetRoleAsync(Guid id)
        {
            var item = (await ListRolesAsync()).FirstOrDefault(r => r.Id == id);
            if (item is null) return null;
            var permissions = await _db.Set<IdentityRoleClaim<Guid>>().AsNoTracking().Where(c => c.RoleId == id && c.ClaimType == ClaimType)
                .Select(c => c.ClaimValue!).OrderBy(p => p).ToListAsync();
            return new RoleDetails
            {
                Id = item.Id, Name = item.Name, Description = item.Description, IsSystem = item.IsSystem, IsStandard = item.IsStandard,
                UserCount = item.UserCount, PermissionCount = item.PermissionCount, Permissions = permissions,
                Conflicts = item.IsSystem ? new() : SeparationOfDuties.Check(permissions).ToList()
            };
        }

        private static string RoleName(string? name)
        {
            var n = (name ?? "").Trim();
            if (n.Length is < 2 or > 60) throw new UserAdminException("The role name is required (2 to 60 characters).");
            if (n.Contains(',')) throw new UserAdminException("A role name cannot contain a comma.");
            return n;
        }

        private static List<string> KnownPermissions(IEnumerable<string> permissions)
        {
            var list = permissions.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).ToList();
            var unknown = list.Where(p => !PermissionCatalog.IsKnown(p)).ToList();
            if (unknown.Count > 0) throw new UserAdminException($"Unknown permission: {string.Join(", ", unknown)}.");
            return list;
        }

        private static string? Description(string? d)
        {
            var t = string.IsNullOrWhiteSpace(d) ? null : d.Trim();
            if (t?.Length > 300) throw new UserAdminException("The description can be up to 300 characters.");
            return t;
        }

        public async Task<Guid> CreateRoleAsync(string name, string? description, IEnumerable<string> permissions, ActorInfo actor)
        {
            var n = RoleName(name);
            var perms = KnownPermissions(permissions);
            if (await _roles.RoleExistsAsync(n)) throw new UserAdminException($"The role '{n}' already exists.");
            var role = new ApplicationRole { Name = n, Description = Description(description) };
            Check(await _roles.CreateAsync(role));
            foreach (var p in perms) Check(await _roles.AddClaimAsync(role, new Claim(ClaimType, p)));
            await _log.WriteAsync(SecurityEventTypes.RoleCreated, actor.Name, targetRole: n, details: $"{perms.Count} permission(s).", ip: actor.Ip);
            return role.Id;
        }

        public async Task UpdateRoleAsync(Guid id, string name, string? description, IEnumerable<string> permissions, ActorInfo actor)
        {
            var role = await _roles.FindByIdAsync(id.ToString()) ?? throw new UserAdminException("The role was not found.");
            var n = RoleName(name);
            var perms = KnownPermissions(permissions);
            if (role.IsSystem)
            {
                // Admin keeps its name and every permission except self-approval; only the description can change.
                role.Description = Description(description);
                Check(await _roles.UpdateAsync(role));
                return;
            }
            var renamed = !string.Equals(role.Name, n, StringComparison.Ordinal);
            if (renamed && StandardRoles.Find(role.Name!) is not null)
                throw new UserAdminException("A standard role keeps its name (the seeder would create it again).");
            if (renamed && await _roles.Roles.AnyAsync(r => r.Id != id && r.NormalizedName == n.ToUpperInvariant()))
                throw new UserAdminException($"The role '{n}' already exists.");

            var oldName = role.Name!;
            role.Name = n;
            role.Description = Description(description);
            Check(await _roles.UpdateAsync(role));

            var current = (await _roles.GetClaimsAsync(role)).Where(c => c.Type == ClaimType).ToList();
            var added = perms.Where(p => current.All(c => c.Value != p)).ToList();
            var removed = current.Where(c => !perms.Contains(c.Value)).ToList();
            foreach (var c in removed) Check(await _roles.RemoveClaimAsync(role, c));
            foreach (var p in added) Check(await _roles.AddClaimAsync(role, new Claim(ClaimType, p)));

            if (added.Count > 0 || removed.Count > 0 || renamed)
            {
                // Members get the change at their next security-stamp check, without signing out.
                foreach (var u in await _users.GetUsersInRoleAsync(n)) await _users.UpdateSecurityStampAsync(u);
                var details = (renamed ? $"Renamed from {oldName}. " : "")
                              + $"Added: {(added.Count == 0 ? "none" : string.Join(", ", added))}. Removed: {(removed.Count == 0 ? "none" : string.Join(", ", removed.Select(c => c.Value)))}.";
                await _log.WriteAsync(SecurityEventTypes.RoleUpdated, actor.Name, targetRole: n, details: details, ip: actor.Ip);
            }
        }

        public async Task DeleteRoleAsync(Guid id, ActorInfo actor)
        {
            var role = await _roles.FindByIdAsync(id.ToString()) ?? throw new UserAdminException("The role was not found.");
            if (role.IsSystem || StandardRoles.Find(role.Name!) is not null)
                throw new UserAdminException("A standard role cannot be deleted. Remove its permissions instead.");
            if ((await _users.GetUsersInRoleAsync(role.Name!)).Count > 0)
                throw new UserAdminException("Users still have this role. Take it away from them first.");
            Check(await _roles.DeleteAsync(role));
            await _log.WriteAsync(SecurityEventTypes.RoleDeleted, actor.Name, targetRole: role.Name, ip: actor.Ip);
        }
    }
}
