namespace Erp.Core.Security
{
    /// <summary>
    /// Access to the sections that have no finer permissions of their own. CRM and Projects are opened by a permission. People (HRM)
    /// is not: HR and Admin manage it by role, and every employee reaches their own profile and leave, whatever their role.
    /// </summary>
    public static class SectionPermissions
    {
        public const string ClaimType = "permission";

        public const string CrmUse = "CRM.Records.Use";
        public const string ProjectsUse = "TPM.Projects.Use";

        /// <summary>Policies, not permissions: who someone is decides them, so they are not in the role editor.</summary>
        public const string HrmManage = "HRM.Manage";
        /// <summary>The employee pages: one's own profile, or everybody's for HR and Admin.</summary>
        public const string HrmProfile = "HRM.Profile";
        public const string HrmOwnLeave = "HRM.OwnLeave";

        /// <summary>The overview page of a module: open to anyone who holds one of its permissions.</summary>
        public const string SalesAny = "Sales.Any";
        public const string PurchaseAny = "PI.Any";
        public const string AccountingAny = "Accounting.Any";

        /// <summary>Claim of a login that belongs to an HRM employee.</summary>
        public const string EmployeeClaim = "employee";

        public static readonly IReadOnlyList<string> All = new[] { CrmUse, ProjectsUse };
    }
}
