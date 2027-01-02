using System.Security.Claims;

namespace Erp.Web.Services
{
    public record NavLink(string Text, string Controller, string Action, string Icon, string? Heading = null, bool NewTab = false,
        (string Key, string Value)? Route = null);

    public record NavModule(string Area, string Title, string Icon, string Tone, string About, NavLink[] Links);

    /// <summary>
    /// The app's navigation, one group per module, for the side menu and the home page. A user gets only the links they can open
    /// (<see cref="PageAccess"/>), and only the modules that have one.
    /// </summary>
    public class NavMenu
    {
        private readonly PageAccess _access;
        public NavMenu(PageAccess access) => _access = access;

        public async Task<IReadOnlyList<NavModule>> ForAsync(ClaimsPrincipal user)
        {
            var mine = new List<NavModule>();
            foreach (var m in Modules)
            {
                var links = new List<NavLink>();
                string? heading = null;
                foreach (var l in m.Links)
                {
                    heading = l.Heading ?? heading;
                    if (!await _access.CanOpenAsync(user, m.Area, l.Controller, l.Action)) continue;
                    links.Add(l with { Heading = heading });   // a heading whose first link is hidden moves to the next one
                    heading = null;
                }
                if (links.Count > 0) mine.Add(m with { Links = links.ToArray() });
            }
            if (!user.IsInRole("Admin") && !user.IsInRole("HR"))
                mine = mine.Select(m => m.Area != "HRM" ? m : m with
                {
                    Title = "My HR", About = "Your profile and leave",
                    Links = m.Links.Select(l => l.Controller == "Employee" ? l with { Text = "My profile", Icon = "bi-person" } : l).ToArray()
                }).ToList();
            return mine;
        }

        private static readonly NavModule[] Modules =
        {
            new NavModule("Sales", "Sales", "bi-bag-check", "tone-indigo", "Customers, quotations, orders, invoices, receipts and the point of sale", Links: new[]
            {
                new NavLink("Overview", "Dashboard", "Index", "bi-speedometer2"),
                new NavLink("Customers", "Customer", "Index", "bi-people"),
                new NavLink("Quotations", "Quotation", "Index", "bi-file-earmark-text"),
                new NavLink("Sales orders", "Order", "Index", "bi-cart-check"),
                new NavLink("Deliveries", "Delivery", "Index", "bi-truck"),
                new NavLink("Invoices", "Invoice", "Index", "bi-receipt"),
                new NavLink("Receipts", "Receipt", "Index", "bi-cash-coin"),
                new NavLink("Returns", "Return", "Index", "bi-arrow-return-left"),
                new NavLink("Credit notes", "CreditNote", "Index", "bi-journal-minus"),
                new NavLink("POS till", "Pos", "Index", "bi-shop", Heading: "Point of sale", NewTab: true),
                new NavLink("POS sales", "PosSale", "Index", "bi-basket"),
                new NavLink("POS sessions", "PosSession", "Index", "bi-clock-history"),
                new NavLink("Terminals", "PosTerminal", "Index", "bi-display"),
                new NavLink("Send to Accounting", "Posting", "Index", "bi-send", Heading: "Setup"),
                new NavLink("Settings", "Settings", "Index", "bi-gear")
            }),
            new NavModule("Construction", "Construction", "bi-buildings", "tone-teal", "Building projects, site expenses, contractors, salaries and reports", Links: new[]
            {
                new NavLink("Projects", "Project", "Index", "bi-buildings"),
                new NavLink("Reports", "Report", "Index", "bi-graph-up"),
                new NavLink("Material register", "MaterialRegister", "Index", "bi-journal-check"),
                new NavLink("Site expenses", "SiteExpense", "Index", "bi-cash-coin"),
                new NavLink("Contractors", "Contractor", "Index", "bi-person-badge", Heading: "Contractors"),
                new NavLink("Work orders", "WorkOrder", "Index", "bi-hammer"),
                new NavLink("Bills and payments", "ContractorEntry", "Index", "bi-receipt"),
                new NavLink("Salary sheets", "SalarySheet", "Index", "bi-people", Heading: "Staff"),
                new NavLink("Staff advances", "StaffAdvance", "Index", "bi-wallet2"),
                new NavLink("Expense heads", "ExpenseHead", "Index", "bi-tags", Heading: "Setup"),
                new NavLink("Settings", "Settings", "Index", "bi-gear")
            }),
            new NavModule("Stakeholders", "Stakeholders", "bi-piggy-bank", "tone-green", "Deposits, dues and statements", Links: new[]
            {
                new NavLink("My deposits", "My", "Index", "bi-wallet2"),
                new NavLink("My profile", "My", "Profile", "bi-person"),
                new NavLink("Stakeholders", "Stakeholder", "Index", "bi-people"),
                new NavLink("Deposits and withdrawals", "Entry", "Index", "bi-cash-coin"),
                new NavLink("Settings", "Settings", "Index", "bi-gear")
            }),
            new NavModule("PurchaseInventory", "Purchase & Inventory", "bi-box-seam", "tone-amber", "Requisitions, purchase orders, receiving, stock and products", Links: new[]
            {
                new NavLink("Overview", "Dashboard", "Index", "bi-speedometer2"),
                new NavLink("Requisitions", "Requisition", "Index", "bi-clipboard-check", Heading: "Buying"),
                new NavLink("Requests for quotation", "Rfq", "Index", "bi-chat-square-quote"),
                new NavLink("Purchase orders", "Order", "Index", "bi-cart"),
                new NavLink("Goods receipts", "Receipt", "Index", "bi-box-arrow-in-down"),
                new NavLink("Direct purchases", "DirectPurchase", "Index", "bi-truck"),
                new NavLink("Supplier invoices", "Invoice", "Index", "bi-receipt-cutoff"),
                new NavLink("Stock on hand", "Stock", "Index", "bi-boxes", Heading: "Stock"),
                new NavLink("Stock issues", "Issue", "Index", "bi-box-arrow-up"),
                new NavLink("Adjustments", "Adjustment", "Index", "bi-sliders"),
                new NavLink("Valuation", "StockReport", "Valuation", "bi-graph-up"),
                new NavLink("Movement summary", "StockReport", "Summary", "bi-arrow-left-right"),
                new NavLink("Reorder list", "StockReport", "Reorder", "bi-exclamation-triangle"),
                new NavLink("Products", "Product", "Index", "bi-tags", Heading: "Master data"),
                new NavLink("Categories", "Category", "Index", "bi-diagram-3"),
                new NavLink("Units", "Unit", "Index", "bi-rulers"),
                new NavLink("Warehouses", "Warehouse", "Index", "bi-building"),
                new NavLink("Suppliers", "Supplier", "Index", "bi-person-vcard"),
                new NavLink("Send to Accounting", "Posting", "Index", "bi-send")
            }),
            new NavModule("Accounting", "Accounting", "bi-calculator", "tone-green", "Vouchers, ledgers, bank, VAT and financial reports", Links: new[]
            {
                new NavLink("Overview", "Dashboard", "Index", "bi-speedometer2"),
                new NavLink("Vouchers", "Voucher", "Index", "bi-journal-text"),
                new NavLink("Chart of accounts", "Account", "Index", "bi-list-nested"),
                new NavLink("Customers", "Party", "Index", "bi-people", Route: ("kind", "Customer")),
                new NavLink("Suppliers", "Party", "Index", "bi-person-vcard", Route: ("kind", "Supplier")),
                new NavLink("Receivables aging", "Party", "Aging", "bi-hourglass-split", Route: ("kind", "Customer")),
                new NavLink("Payables aging", "Party", "Aging", "bi-hourglass-bottom", Route: ("kind", "Supplier")),
                new NavLink("Bank reconciliation", "Bank", "Index", "bi-bank", Heading: "Bank & tax"),
                new NavLink("Cheques", "Bank", "Cheques", "bi-credit-card-2-front"),
                new NavLink("Tax codes", "Tax", "Index", "bi-percent"),
                new NavLink("VAT summary", "Tax", "Summary", "bi-pie-chart"),
                new NavLink("Tax register", "Tax", "Register", "bi-journal-bookmark"),
                new NavLink("Reports", "Report", "Index", "bi-bar-chart-line", Heading: "Reports & setup"),
                new NavLink("Fiscal years", "FiscalYear", "Index", "bi-calendar3"),
                new NavLink("Audit trail", "Audit", "Index", "bi-shield-check")
            }),
            new NavModule("HRM", "People (HRM)", "bi-person-badge", "tone-sky", "Employees, departments, leave and holidays", Links: new[]
            {
                new NavLink("Employees", "Employee", "Index", "bi-people"),   // "My profile" for those who only see their own
                new NavLink("Companies", "Company", "Index", "bi-buildings"),
                new NavLink("Departments", "Department", "Index", "bi-diagram-2"),
                new NavLink("Designations", "Designation", "Index", "bi-award"),
                new NavLink("Apply for leave", "Leave", "Apply", "bi-calendar-plus", Heading: "Leave"),
                new NavLink("Leave approvals", "Leave", "Approvals", "bi-calendar-check"),
                new NavLink("Leave report", "Leave", "Report", "bi-calendar-range"),
                new NavLink("Leave policies", "LeavePolicy", "Index", "bi-file-ruled"),
                new NavLink("Entitlements", "Entitlement", "Index", "bi-calendar2-week"),
                new NavLink("Holidays", "Holiday", "Index", "bi-sun")
            }),
            new NavModule("CRM", "CRM", "bi-person-lines-fill", "tone-rose", "Companies, contacts and domains", Links: new[]
            {
                new NavLink("Companies", "Company", "Index", "bi-buildings"),
                new NavLink("Contacts", "Contact", "Index", "bi-person-rolodex"),
                new NavLink("Domains", "Domain", "Index", "bi-globe2"),
                new NavLink("Mother companies", "MotherCompany", "Index", "bi-diagram-3")
            }),
            new NavModule("TPM", "Projects", "bi-kanban", "tone-violet", "Projects, maintenance and tasks", Links: new[]
            {
                new NavLink("Projects", "ProjectItem", "ProjectDashBoard", "bi-kanban"),
                new NavLink("Project items", "ProjectItem", "Index", "bi-collection"),
                new NavLink("Maintenance", "ProjectItem", "MaintenanceProject", "bi-tools"),
                new NavLink("Tasks", "ProjectTasks", "Index", "bi-check2-square")
            }),
            new NavModule("Admin", "Administration", "bi-shield-lock", "tone-slate", "Users, roles and the security log", Links: new[]
            {
                new NavLink("Users", "Users", "Index", "bi-person-gear"),
                new NavLink("Roles", "Roles", "Index", "bi-person-badge"),
                new NavLink("Security log", "SecurityLog", "Index", "bi-shield-lock")
            })
        };
    }
}
