using System.Text.RegularExpressions;
using Erp.Core.Security;
using Erp.Modules.Accounting.Security;
using Erp.Modules.Construction.Security;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.Sales.Security;
using Erp.Modules.Stakeholders.Security;

namespace Erp.Infrastructure.Security
{
    /// <summary>One permission as the role editor shows it.</summary>
    public record PermissionInfo(string Name, string Module, string Group, string Label, string? Warning);

    /// <summary>
    /// Every permission of every module, in one place, with a readable label. Infrastructure references all modules, so it is
    /// the one project that can list them all. HRM has none: it goes by role name and by being an employee (see SectionPermissions).
    /// </summary>
    public static class PermissionCatalog
    {
        public const string ClaimType = "permission";

        private static readonly Dictionary<string, string> Warnings = new(StringComparer.Ordinal)
        {
            [AccountingPermissions.VoucherSelfApprove] = "Switches maker-checker off: lets a person approve their own vouchers.",
            [PurchaseInventoryPermissions.SelfApprove] = "Switches maker-checker off: lets a person approve their own requisitions and orders.",
            [SalesPermissions.SelfApprove] = "Switches maker-checker off: lets a person approve their own sales orders.",
            [AccountingPermissions.PeriodReopen] = "Reopening a closed period lets posted figures change.",
            [AccountingPermissions.YearClose] = "Closes the fiscal year.",
            [AdminPermissions.RoleManage] = "Can give any permission to any role, including their own.",
            [AdminPermissions.UserManage] = "Can give any role to any user, including themselves.",
        };

        public static IReadOnlyList<PermissionInfo> All { get; } = Build();

        public static IReadOnlySet<string> Names { get; } = All.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        public static IReadOnlyList<string> Modules { get; } = All.Select(p => p.Module).Distinct().ToList();

        public static bool IsKnown(string permission) => Names.Contains(permission);

        public static PermissionInfo? Find(string permission) => All.FirstOrDefault(p => p.Name == permission);

        /// <summary>Permissions that switch maker-checker off. Never given by default, not even to Admin.</summary>
        public static IReadOnlySet<string> SelfApproval { get; } = new HashSet<string>(StringComparer.Ordinal)
        {
            AccountingPermissions.VoucherSelfApprove, PurchaseInventoryPermissions.SelfApprove, SalesPermissions.SelfApprove
        };

        /// <summary>
        /// What Admin holds: everything except self-approval in Purchase and Sales. Accounting gives the seeded Admin voucher
        /// self-approval on purpose, so that a lone administrator can post (see the Accounting progress log).
        /// </summary>
        public static IEnumerable<string> AdminDefaults =>
            All.Select(p => p.Name).Where(p => !SelfApproval.Contains(p) || p == AccountingPermissions.VoucherSelfApprove);

        private static List<PermissionInfo> Build()
        {
            var list = new List<PermissionInfo>();
            void Add(string module, IEnumerable<string> names)
            {
                foreach (var n in names)
                {
                    var parts = n.Split('.');
                    var group = Words(parts.Length > 2 ? parts[1] : parts[0]);
                    var action = Words(parts[^1]);
                    list.Add(new PermissionInfo(n, module, group, parts.Length > 2 ? action : group, Warnings.GetValueOrDefault(n)));
                }
            }
            Add("Accounting", AccountingPermissions.All);
            Add("Purchase & Inventory", PurchaseInventoryPermissions.All);
            Add("Sales", SalesPermissions.All.Where(p => !p.StartsWith("POS.", StringComparison.Ordinal)));
            Add("POS", SalesPermissions.All.Where(p => p.StartsWith("POS.", StringComparison.Ordinal)));
            Add("Construction", ConstructionPermissions.All);
            Add("Stakeholders", StakeholderPermissions.All);
            Add("CRM", new[] { SectionPermissions.CrmUse });
            Add("Projects", new[] { SectionPermissions.ProjectsUse });
            Add("Administration", AdminPermissions.All);
            return list;
        }

        /// <summary>"SelfApprove" -> "Self approve", "Pr" -> "Requisition" and the like.</summary>
        private static string Words(string s)
        {
            var known = s switch { "Pr" => "Requisition", "Po" => "Purchase order", "Rfq" => "RFQ", "Vat" => "VAT", "Pos" => "POS", _ => null };
            if (known is not null) return known;
            var spaced = Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");
            return spaced.Length == 0 ? s : char.ToUpperInvariant(spaced[0]) + spaced[1..].ToLowerInvariant();
        }
    }
}
