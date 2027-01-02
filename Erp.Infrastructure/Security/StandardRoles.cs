using Erp.Core.Security;
using Erp.Modules.Accounting.Security;
using Erp.Modules.PurchaseInventory.Security;
using Erp.Modules.Sales.Security;
using A = Erp.Modules.Accounting.Security.AccountingPermissions;
using PI = Erp.Modules.PurchaseInventory.Security.PurchaseInventoryPermissions;
using S = Erp.Modules.Sales.Security.SalesPermissions;
using C = Erp.Modules.Construction.Security.ConstructionPermissions;
using K = Erp.Modules.Stakeholders.Security.StakeholderPermissions;

namespace Erp.Infrastructure.Security
{
    public record StandardRole(string Name, string Description, IReadOnlyList<string> Permissions);

    /// <summary>
    /// The ready-made roles. The seeder creates each one that is missing and gives it these permissions once: when the role is
    /// created, or when it exists with no permission at all. After that the role belongs to the administrators, who may change it.
    /// Admin is the exception: it always holds every permission except self-approval.
    /// </summary>
    public static class StandardRoles
    {
        public const string Admin = "Admin";

        private static readonly string[] AccountingView =
            { A.AccountView, A.PeriodView, A.VoucherView, A.ReportView, A.TaxView, A.BankView };

        private static readonly string[] ProcurementOfficer =
            { PI.ProductView, PI.SupplierView, PI.SupplierManage, PI.RfqView, PI.RfqManage, PI.PrView, PI.PrManage, PI.PoView, PI.PoManage,
              PI.ReceiptView, PI.StockView, PI.InvoiceView };

        private static readonly string[] Storekeeper =
            { PI.ProductView, PI.PoView, PI.ReceiptView, PI.ReceiptManage, PI.ReceiptInspect, PI.StockView,
              PI.IssueView, PI.IssueManage, PI.AdjustmentView, PI.AdjustmentManage, PI.DirectPurchaseView, PI.DirectPurchaseManage,
              S.OrderView, S.DeliveryPost };

        private static readonly string[] SalesExecutive =
            { S.CustomerView, S.CustomerManage, S.QuotationManage, S.OrderView, S.OrderManage, S.InvoiceManage, S.ReceiptManage,
              PI.ProductView, PI.StockView };

        // Construction: the site engineer enters, the project manager posts. Posting creates draft journals, which needs
        // Accounting's Voucher.Create.
        private static readonly string[] SiteEngineer =
            { C.ProjectView, C.ExpenseView, C.ExpenseManage, C.ContractorView, C.ContractorManage, C.SalaryView, C.SalaryManage,
              C.RegisterView, C.RegisterManage,
              PI.ProductView, PI.StockView, PI.IssueView, PI.IssueManage, PI.DirectPurchaseView, PI.DirectPurchaseManage };

        private static readonly string[] Cashier = { S.PosSell, S.PosSessionManage, S.PosCustomerCreate };

        public static IReadOnlyList<StandardRole> All { get; } = new[]
        {
            new StandardRole(Admin, "System administrator: every permission. Self-approval only for Accounting vouchers, so that a lone administrator can post.", PermissionCatalog.AdminDefaults.ToList()),
            new StandardRole("Finance Manager", "Head of accounts: all of Accounting, closing periods and years, sending Sales and Purchase entries to Accounting.",
                A.All.Where(p => p != A.VoucherSelfApprove)
                    .Concat(new[] { PI.PostingManage, PI.InvoiceView, PI.StockView, S.PostingManage, S.ReportView, S.OrderView,
                        K.StakeholderView, K.StakeholderManage, K.EntryView, K.EntryPost, K.WithdrawalApprove, K.SetupManage }).ToList()),
            new StandardRole("Accountant", "Accounts staff: prepares vouchers and supplier invoices; cannot approve or post, close periods or change setup.",
                AccountingView.Concat(new[] { A.VoucherCreate, A.VoucherEdit, A.BankReconcile, PI.InvoiceView, PI.InvoiceManage, PI.ReceiptView,
                    K.StakeholderView, K.StakeholderManage, K.EntryView, K.EntryManage, K.EntryPost }).ToList()),
            new StandardRole("Procurement Officer", "Buyer: requisitions, RFQs, draft purchase orders and suppliers.", ProcurementOfficer),
            new StandardRole("Procurement Manager", "Head of purchase: approves requisitions and orders, awards RFQs, approves invoice price differences.",
                ProcurementOfficer.Concat(new[] { PI.PrApprove, PI.PoApprove, PI.RfqAward, PI.InvoiceApproveMismatch }).ToList()),
            new StandardRole("Storekeeper", "Warehouse staff: records and inspects goods received, prepares issues and adjustments, delivers sales orders.", Storekeeper),
            new StandardRole("InventoryManager", "Stock control: posts receipts and issues, approves adjustments, keeps the product directory, warehouses and sale prices.",
                Storekeeper.Concat(new[] { PI.ReceiptPost, PI.IssuePost, PI.AdjustmentApprove, PI.ProductManage, PI.WarehouseManage, PI.DirectPurchasePost }).ToList()),
            new StandardRole("Sales Executive", "Sales staff: customers, quotations, orders, invoices (draft) and customer receipts.", SalesExecutive),
            new StandardRole("Sales Manager", "Head of sales: approves orders, posts invoices, returns, discounts above the limit, customer prices.",
                SalesExecutive.Concat(new[] { S.OrderApprove, S.InvoicePost, S.ReturnManage, S.Discount, S.PriceManage, S.VatOverride, S.ReportView }).ToList()),
            new StandardRole("Cashier", "POS staff: opens and closes their session, sells, adds a walk-in customer. No returns, no discount above the limit.", Cashier),
            new StandardRole("POS Supervisor", "Shift lead: everything a cashier does, plus returns, discounts above the limit and the POS sales and session reports.",
                Cashier.Concat(new[] { S.PosReturn, S.PosDiscount, S.OrderView, S.ReportView }).ToList()),
            new StandardRole("Site Incharge", "Construction site: writes the material register (what the site received) and sees nothing else in the system.",
                new[] { C.RegisterView, C.RegisterManage }),
            new StandardRole("Site Engineer", "Construction site staff: enters site expenses, contractor bills and payments, salary sheets and advances, material issues and site purchases (drafts).", SiteEngineer),
            new StandardRole("Project Manager", "Head of construction: projects, construction setup, posts site expenses, contractor entries, salaries, material issues and site purchases.",
                SiteEngineer.Concat(new[] { C.ProjectManage, C.SetupManage, C.ExpensePost, C.ContractorPost, C.SalaryPost, C.RegisterMarkEntered, PI.IssuePost, PI.DirectPurchasePost,
                    PI.WarehouseManage, A.VoucherCreate }).ToList()),
            new StandardRole(K.PortalRole, "Outside depositor: sees only their own deposits, dues, statement and contact details, and nothing else in the system.",
                new[] { K.PortalOwn }),
            new StandardRole("Construction Viewer", "For a stakeholder who may follow the building work: sees the construction reports and site expenses, changes nothing. Give it together with Stakeholder to show their deposits too.",
                new[] { C.ReportView, C.ExpenseView }),
            new StandardRole("Auditor", "Read-only: sees every module's lists and reports and the security log; changes nothing.",
                PermissionCatalog.All.Select(p => p.Name).Where(p => p.EndsWith(".View", StringComparison.Ordinal)).ToList()),
            // HRM has no permissions: HR is checked by name, and every employee has their own profile and leave.
            new StandardRole("HR", "Human resources: sees and manages all employees (HRM checks this role by name).", Array.Empty<string>()),
            new StandardRole("Employee", "Every staff member: own profile and leave (HRM).", Array.Empty<string>()),
        };

        public static StandardRole? Find(string name) => All.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
