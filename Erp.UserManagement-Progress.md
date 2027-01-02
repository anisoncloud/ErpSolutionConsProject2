# User management: progress log

Users, roles and security for the whole ERP. Built in steps agreed with the owner on 2026-12-10:

1. User management screens.
2. Seeded standard roles.
3. Security basics.
4. Scopes: company, warehouse, POS terminal.
5. Limits: approval amounts, discount limits per role, a manager PIN at the till.
6. HRM, CRM and Projects permissions.

## Decisions
- **Every login belongs to an employee, or since 2026-12-28 to an outside stakeholder** (made on the stakeholder's page, see the change log). Administration > Users creates a login from an HRM employee who has none, and links `Employee.UserId`. HRM's own employee form still creates a login as well, in one transaction with the employee: both are made or neither (2026-12-22). There is no self-registration: `/Account/Register` was removed.
- **Permissions stay as they were:** one permission is one policy and one role claim (`permission`). `Erp.Infrastructure/Security/PermissionCatalog.cs` lists all of them, with readable labels. Administration has its own permissions in `Erp.Core/Security/AdminPermissions.cs`: `Admin.User.View`, `Admin.User.Manage`, `Admin.Role.Manage` and `Admin.Audit.View`.
- **Standard roles** (`StandardRoles.cs`):
  - Admin
  - Finance Manager and Accountant
  - Procurement Officer and Procurement Manager
  - Storekeeper and InventoryManager
  - Sales Executive and Sales Manager
  - Cashier and POS Supervisor
  - Auditor
  - HR and Employee

  The seeder gives a standard role its permissions only once: when the role is created, or when it has no permission at all. After that, administrators own the role. Standard roles keep their names and cannot be deleted.
- **Admin** is a system role. Its permissions are fixed to `PermissionCatalog.AdminDefaults`: everything, with self-approval only for Accounting vouchers, as Accounting has always seeded it.
- **Separation of duties** (`SeparationOfDuties.cs`): 8 risky pairs, plus any self-approval permission. These are warnings on the user and role pages, not blocks. Admin users get no warnings.
- **Security basics:**
  - Passwords need at least 8 characters, with a digit, an upper and a lower case letter.
  - Five wrong passwords lock the login for 15 minutes. An administrator can unlock it.
  - A temporary password (new login, reset, HRM-created login, or the first seeded admin) must be changed before the app can be used (`MustChangePasswordFilter`).
  - A disabled login, or one whose employee is inactive or deleted, cannot sign in (`ErpSignInManager`). Open sessions end within 2 minutes, which is the security-stamp check interval.
  - A change to a user's roles or a role's permissions reaches that user within 2 minutes, without signing out.
  - Sign-in only redirects to local addresses.
  - Temporary passwords are shown once, on the page after saving. They are never put in TempData or the log.
- **Security log** (`identity.SecurityEvents`) records: sign-in, failed, blocked, locked out, sign-out, password changed or reset, user created, enabled, disabled or unlocked, roles changed, and role created, updated or deleted.
- **Sidebar:** a module is shown only to users holding one of its permissions. Since 2027-01-02 the menu and the home page show only links the user can open, read from each page's own policy (`PageAccess`, `NavMenu`). The POS till button needs `POS.Sell`.

## Status
| Step | What | Status |
|---|---|---|
| 1 | Users (list, create from employee, roles, enable/disable, unlock, temporary password), Roles (permission editor), My account, change password | Done (migration `UserManagement`, not yet applied) |
| 2 | Standard roles seeded once | Done |
| 3 | Password policy, lockout, block disabled/left employees, forced password change, security log, no self-registration | Done |
| 4 | Scopes (company, warehouse, POS terminal per user) | Not started |
| 5 | Limits (approval amounts, discount per role, manager PIN at the till) | Not started |
| 6 | HRM/CRM/Projects permissions | Done 2027-01-02: CRM and Projects one permission each; HRM by role HR/Admin, employees only their own profile and leave |

## Known gaps
- No two-factor sign-in yet: suggested for Admin and Finance.
- No "forgot password" by email: an administrator sets a temporary password.
- An existing database keeps its seeded admin with the password `Admin@123`, and that admin is **not** forced to change it: the flag is set only for a newly seeded admin. Change it from My account.
- Existing roles in an existing database keep their claims. The new standard roles are created and seeded. HR, InventoryManager and Employee get their standard permissions only if they still have none.
- Passwords set before the new policy keep working until they are changed.
- Separation-of-duties rules are fixed in code. They are not editable on screen.
- HRM's employee form still creates a login with a typed password, and has no "deactivate employee" action yet (`EmployeeService.DeactivateAsync` is not implemented). Setting `Employee.IsActive = false` by any means blocks the login.
- In-memory tests cannot check transactions or the unique email index.

## Change log (newest first)

### 2027-01-02: everyone sees only what their role opens
- HRM, CRM and Projects no longer open to every signed-in user. CRM needs `CRM.Records.Use` and Projects `TPM.Projects.Use` (only Admin holds them; tick them for the roles that need them). HRM is for HR and Admin; anyone with an employee record gets their own profile, leave application and leave report, whatever their role (claim `employee`). Leave approvals need the Manager role, as deciding already did. Names in `Erp.Core/Security/SectionPermissions.cs`.
- The overview pages of Sales, Purchase & Inventory and Accounting need a permission of that module; before, a sign-in was enough.
- Menu, home page and overview tiles are built from the pages' own policies. An outside stakeholder's home is My deposits, with an Expense report button for those who may open the construction reports; contact details and password are on their own page, My profile. `if-allowed` on a link shows plain text, or nothing, to someone who cannot open it.
- New standard role **Construction Viewer** (`CON.Report.View`, `CON.Expense.View`) for stakeholders who may follow the building work.
- Stakeholders no longer send in their own deposits: that needs the new `STK.Portal.Deposit`, which only Admin holds. Ticking it for the Stakeholder role turns it on.
- No migration. Not committed yet.

### 2026-12-28: logins for outside stakeholders
- New permissions `STK.*` and a standard role **Stakeholder** (only `STK.Portal.Own`). Finance Manager and Accountant get Stakeholders permissions in a new database; in an existing one tick them by hand.
- `UserAdministrationService`: `CreateForStakeholderAsync` (a login for an outside person), `LinkStakeholderAsync` and `UnlinkStakeholderAsync` (an employee's existing login).
- `RegisterOnlyFilter` became `SectionOnlyFilter`: it also holds an outside stakeholder to their own pages. Their login carries the claim `outside_stakeholder`, so taking the role away does not open HRM, CRM or Projects.
- Migration `AddStakeholders`. Commit `903f521`.

### 2026-12-22 (HRM employee and login made together or not at all)
- `Erp.Web/Areas/HRM/Controllers/EmployeeController.Create`: the login, its role and the HRM employee are made in one
  transaction and every step is checked; any failure (login refused, role not added, employee refused such as a duplicate
  code, or a database error) rolls back all of it and shows the reasons on the form. Before, the employee's result was not
  checked, so a refused employee left a login with its role and no employee. The role must be chosen and must exist. The
  login now also carries the employee code (as Administration > Users does).
- `query/EmployeeLoginMismatch.sql` (read-only): logins with no employee, employees with no login, logins on more than one
  employee, to find what the old behaviour left behind.
- Not tested: no test project covers Erp.Web, and the in-memory test database has no transactions. Not tried in a browser.
- Commit `2177d6d` (branch `master`).

### 2026-12-19 (Construction slice 8)
- Two standard roles for Construction: "Site Engineer" and "Project Manager" (`Erp.Infrastructure/Security/StandardRoles.cs`),
  seeded on start-up when missing. Test assertions in `UserAdministrationTests`.
- Commit `6cf121d` (branch `construction-module`).

### 2026-12-10 (steps 1-3, branch `user-management`)
- **Core:** `AdminPermissions`, `SecurityEvent` and `SecurityEventTypes`. New `ApplicationUser.MustChangePassword` and `LastSignInAt`. New `ApplicationRole.IsSystem`.
- **Infrastructure:**
  - `Security/PermissionCatalog`, `StandardRoles` and `SeparationOfDuties`.
  - `Identity/SecurityLog` and `UserAdministrationService`, with the user and role rules: no disabling yourself, the last active Admin is protected, Admin's permissions are fixed, standard roles can't be deleted or renamed, a role is deleted only when no one has it, an employee gets one login, and an inactive employee gets none.
  - `IdentitySeeder` rewritten. `AccountingSeeder` no longer re-grants Accountant.
  - Migration `UserManagement`: three columns, plus the `identity.SecurityEvents` table.
- **Web:**
  - `ErpSignInManager` and `ErpClaimsPrincipalFactory`, `MustChangePasswordFilter`.
  - `Program.cs`: password policy, lockout, 2-minute stamp check, admin policies.
  - `AccountController`: Register removed, local redirects only, logging, My account, change password. Added the `AccessDenied` view, which was missing.
  - New area `Admin`: Users, Roles, Security log.
  - The old `RoleController` and its views were removed.
  - The sidebar is permission-aware.
  - HRM-created logins must change their password.
- **Tests:** new project `Erp.Infrastructure.Tests` (13 tests: catalog, standard roles, seeder, users, roles, separation of duties, password generation). All test projects pass.
- **Not yet run against a real database:** apply the migration, then follow the checklist in the plan (sign in as admin, create a cashier, forced password change, lockout, disable, security log).
- Commit: `cab6534` (branch `user-management`).
