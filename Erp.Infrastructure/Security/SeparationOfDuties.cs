using A = Erp.Modules.Accounting.Security.AccountingPermissions;
using PI = Erp.Modules.PurchaseInventory.Security.PurchaseInventoryPermissions;
using S = Erp.Modules.Sales.Security.SalesPermissions;
using K = Erp.Modules.Stakeholders.Security.StakeholderPermissions;

namespace Erp.Infrastructure.Security
{
    /// <summary>Two duties one person should not hold together, and why.</summary>
    public record DutyConflict(string First, string Second, string Reason);

    /// <summary>
    /// Risky combinations of permissions in one user, whatever roles they come from. These are warnings, not blocks: a small team
    /// may have to accept some of them. Self-approval permissions are reported on their own.
    /// </summary>
    public static class SeparationOfDuties
    {
        public static IReadOnlyList<DutyConflict> Rules { get; } = new[]
        {
            new DutyConflict(PI.PoManage, PI.InvoiceApproveMismatch,
                "The person who places purchase orders can also approve supplier invoices that differ from the order price."),
            new DutyConflict(PI.ReceiptPost, PI.InvoiceManage,
                "The person who takes goods into stock can also enter the supplier's bill for them."),
            new DutyConflict(PI.AdjustmentManage, PI.AdjustmentApprove,
                "The person who prepares stock adjustments can also approve them (stock can be written off without a second person)."),
            new DutyConflict(S.InvoiceManage, S.ReceiptManage,
                "The person who bills customers can also record the money received from them."),
            new DutyConflict(S.PosSell, S.PosReturn,
                "A cashier who can also take returns can refund a sale without a supervisor."),
            new DutyConflict(S.PosSell, A.VoucherPost,
                "A cashier who can also post vouchers can record the till's cash in the books themselves."),
            new DutyConflict(K.EntryManage, K.WithdrawalApprove,
                "The person who enters a stakeholder's withdrawal can also approve it."),
            new DutyConflict(A.VoucherCreate, A.VoucherApprove,
                "The person who prepares vouchers can also approve them (maker-checker still stops approving one's own)."),
        };

        /// <summary>The conflicts in a set of permissions, plus one entry per self-approval permission held.</summary>
        public static IReadOnlyList<string> Check(IEnumerable<string> permissions)
        {
            var held = permissions.ToHashSet(StringComparer.Ordinal);
            var found = Rules.Where(r => held.Contains(r.First) && held.Contains(r.Second))
                .Select(r => $"{Label(r.First)} + {Label(r.Second)}: {r.Reason}").ToList();
            found.AddRange(PermissionCatalog.SelfApproval.Where(held.Contains).Select(p => $"{Label(p)}: {PermissionCatalog.Find(p)?.Warning}"));
            return found;
        }

        private static string Label(string permission) =>
            PermissionCatalog.Find(permission) is { } p ? $"{p.Module} / {p.Group} / {p.Label}" : permission;
    }
}
