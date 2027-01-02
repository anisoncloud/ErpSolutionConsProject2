using Erp.Core.Security;
using Erp.Core.Contracts.Crm;
using Erp.Core.Identity;
using Erp.Core.Interfaces;
using Erp.Core.Services;
using Erp.Infrastructure.Data;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Infrastructure.Repositories.HRM;
using Erp.Modules.Accounting.Data;
using Erp.Modules.Construction.Data;
using Erp.Modules.PurchaseInventory.Data;
using Erp.Modules.Sales.Data;
using Erp.Modules.Stakeholders.Data;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.CRM.Repositories;
using Erp.Modules.CRM.Services;
using Erp.Modules.HRM.Data;
using Erp.Modules.HRM.Repositories;
using Erp.Modules.HRM.Services;
using Erp.Modules.TPM.Repositories;
using Erp.Modules.TPM.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// A user given a temporary password must change it before using anything else.
// Someone who only keeps the material register (Site Incharge), or is an outside stakeholder, is held to that section.
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<Erp.Web.Services.MustChangePasswordFilter>();
    options.Filters.Add<Erp.Web.Services.SectionOnlyFilter>();
});


builder.Services.AddDbContext<AppDbContext>(options =>
options.UseSqlServer(
    builder.Configuration.GetConnectionString("ErpSolutionConn")));
builder.Services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
{
    // Password policy: at least 8 characters with a digit, an upper and a lower case letter.
    options.Password.RequiredLength = 8;
    options.Password.RequireDigit = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.User.RequireUniqueEmail = true;
    options.SignIn.RequireConfirmedAccount = false; // set true if you add email confirmation
    // Five wrong passwords lock the login for 15 minutes (an administrator can unlock it sooner).
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.AllowedForNewUsers = true;
})
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager<Erp.Web.Services.ErpSignInManager>()
    .AddClaimsPrincipalFactory<Erp.Web.Services.ErpClaimsPrincipalFactory>()
    .AddDefaultTokenProviders();
// Sessions are checked against the database every 2 minutes: a disabled user, a user whose employee left, or a change to a
// user's roles or a role's permissions takes effect within that time.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(2));
// The account pages use the custom sign-in manager by its own type (for the reason a sign-in is blocked).
builder.Services.AddScoped(sp => (Erp.Web.Services.ErpSignInManager)sp.GetRequiredService<SignInManager<Erp.Core.Identity.ApplicationUser>>());
builder.Services.AddAuthorization(options =>
{
    foreach (var permission in Erp.Core.Security.AdminPermissions.All)
        options.AddPolicy(permission, policy => policy.RequireClaim(Erp.Core.Security.AdminPermissions.ClaimType, permission));
    foreach (var permission in SectionPermissions.All)
        options.AddPolicy(permission, policy => policy.RequireClaim(SectionPermissions.ClaimType, permission));
    void AnyIn(string name, params string[] prefixes) => options.AddPolicy(name, policy => policy.RequireAssertion(c =>
        c.User.FindAll(SectionPermissions.ClaimType).Any(p => prefixes.Any(x => p.Value.StartsWith(x, StringComparison.Ordinal)))));
    AnyIn(SectionPermissions.SalesAny, "Sales.", "POS.");
    AnyIn(SectionPermissions.PurchaseAny, "PI.");
    AnyIn(SectionPermissions.AccountingAny, "Accounting.");
    options.AddPolicy(SectionPermissions.HrmManage, policy => policy.RequireRole("Admin", "HR"));
    options.AddPolicy(SectionPermissions.HrmOwnLeave, policy => policy.RequireClaim(SectionPermissions.EmployeeClaim));
    options.AddPolicy(SectionPermissions.HrmProfile, policy => policy.RequireAssertion(c =>
        c.User.HasClaim(SectionPermissions.EmployeeClaim, "true") || c.User.IsInRole("Admin") || c.User.IsInRole("HR")));
});
builder.Services.AddSingleton<Erp.Web.Services.PageAccess>();
builder.Services.AddSingleton<Erp.Web.Services.NavMenu>();
builder.Services.AddScoped<Erp.Infrastructure.Identity.ISecurityLog, Erp.Infrastructure.Identity.SecurityLog>();
builder.Services.AddScoped<Erp.Infrastructure.Identity.IUserAdministrationService, Erp.Infrastructure.Identity.UserAdministrationService>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    // The POS API answers 401/403 instead of redirecting to the login page.
    options.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        else ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        else ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
});
// The POS page sends the anti-forgery token in this header on API calls (forms keep using the hidden field).
builder.Services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");
builder.Services.AddAccountingModule();
builder.Services.AddPurchaseInventoryModule();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IAccountingUserContext, Erp.Web.Services.WebAccountingUserContext>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IAuditService, Erp.Modules.Accounting.Services.AuditService>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IAccountService, Erp.Modules.Accounting.Services.AccountService>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IFiscalYearService, Erp.Modules.Accounting.Services.FiscalYearService>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IVoucherService, Erp.Modules.Accounting.Services.VoucherService>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IPartyService, Erp.Modules.Accounting.Services.PartyService>();
builder.Services.AddSingleton<Erp.Modules.Accounting.Services.ITaxPolicy, Erp.Modules.Accounting.Services.BangladeshTaxPolicy>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.ITaxService, Erp.Modules.Accounting.Services.TaxService>();
builder.Services.AddSingleton<Erp.Modules.Accounting.Services.IBankStatementParser, Erp.Modules.Accounting.Services.CsvBankStatementParser>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IBankService, Erp.Modules.Accounting.Services.BankService>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IAccountingEventPublisher, Erp.Modules.Accounting.Services.AccountingEventPublisher>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IAuditQueryService, Erp.Modules.Accounting.Services.AuditQueryService>();
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.IAccountingIntegrationService, Erp.Modules.Accounting.Services.AccountingIntegrationService>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.IReportService, Erp.Modules.Accounting.Services.ReportService>();
// Purchase & Inventory. Suppliers live in its directory; approving the first order creates the Accounting party (ISupplierPartyService).
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.ISupplierQuery, Erp.Modules.Accounting.Services.SupplierQuery>();
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.ISupplierPartyService, Erp.Modules.Accounting.Services.SupplierPartyService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.ISupplierDirectoryService, Erp.Modules.PurchaseInventory.Services.SupplierDirectoryService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IPurchaseInventoryUserContext, Erp.Web.Services.WebPurchaseInventoryUserContext>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IProductCatalogService, Erp.Modules.PurchaseInventory.Services.ProductCatalogService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IProcurementService, Erp.Modules.PurchaseInventory.Services.ProcurementService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IPurchasingService, Erp.Modules.PurchaseInventory.Services.PurchasingService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IReceivingService, Erp.Modules.PurchaseInventory.Services.ReceivingService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IInventoryService, Erp.Modules.PurchaseInventory.Services.InventoryService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IStockDocumentService, Erp.Modules.PurchaseInventory.Services.StockDocumentService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IStockReportService, Erp.Modules.PurchaseInventory.Services.StockReportService>();
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.IPurchaseAccountingGateway, Erp.Modules.Accounting.Services.PurchaseAccountingGateway>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.ISupplierInvoiceService, Erp.Modules.PurchaseInventory.Services.SupplierInvoiceService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IOrderPaymentService, Erp.Modules.PurchaseInventory.Services.OrderPaymentService>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IAccountingPostingService, Erp.Modules.PurchaseInventory.Services.AccountingPostingService>();
// Direct purchases (site buying, cash purchases); projects come from Construction through IProjectLookup.
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Services.IDirectPurchaseService, Erp.Modules.PurchaseInventory.Services.DirectPurchaseService>();
// Sales & POS. Accounting is reached only through ISalesAccountingGateway.
builder.Services.AddSalesModule();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ISalesUserContext, Erp.Web.Services.WebSalesUserContext>();
builder.Services.AddScoped<Erp.Modules.Accounting.Services.SalesAccountingGateway>();
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.ISalesAccountingGateway>(sp => sp.GetRequiredService<Erp.Modules.Accounting.Services.SalesAccountingGateway>());
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.ISalesPostingGateway>(sp => sp.GetRequiredService<Erp.Modules.Accounting.Services.SalesAccountingGateway>());
builder.Services.AddScoped<Erp.Core.Contracts.Inventory.IStockService, Erp.Modules.PurchaseInventory.Services.SalesStockService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ISalesSettingsService, Erp.Modules.Sales.Services.SalesSettingsService>();
// Customer directory: a prospect becomes an Accounting customer on its first credit sale (ISalesCustomerPartyService); CRM companies can be added.
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.ISalesCustomerPartyService, Erp.Modules.Accounting.Services.SalesCustomerPartyService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ICustomerDirectoryService, Erp.Modules.Sales.Services.CustomerDirectoryService>();
// Prices: products come from Purchase & Inventory's catalog (IProductCatalogQuery); services sell only at customer prices.
builder.Services.AddScoped<Erp.Core.Contracts.Inventory.IProductCatalogQuery, Erp.Modules.PurchaseInventory.Services.ProductCatalogQuery>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.IPricingService, Erp.Modules.Sales.Services.PricingService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.IQuotationService, Erp.Modules.Sales.Services.QuotationService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ISalesOrderService, Erp.Modules.Sales.Services.SalesOrderService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.IDeliveryService, Erp.Modules.Sales.Services.DeliveryService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ISalesInvoiceService, Erp.Modules.Sales.Services.SalesInvoiceService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ICustomerReceiptService, Erp.Modules.Sales.Services.CustomerReceiptService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ICreditNoteService, Erp.Modules.Sales.Services.CreditNoteService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.ISalesReturnService, Erp.Modules.Sales.Services.SalesReturnService>();
// POS: one service behind the device API (api/pos/v1) and the back-office terminal, session and sale screens.
builder.Services.AddScoped<Erp.Modules.Sales.Services.PosService>();
builder.Services.AddScoped<Erp.Modules.Sales.Services.IPosApiService>(sp => sp.GetRequiredService<Erp.Modules.Sales.Services.PosService>());
builder.Services.AddScoped<Erp.Modules.Sales.Services.IPosAdminService>(sp => sp.GetRequiredService<Erp.Modules.Sales.Services.PosService>());
builder.Services.AddScoped<Erp.Modules.Sales.Services.ISalesPostingService, Erp.Modules.Sales.Services.SalesPostingService>();
// Construction: projects (sites) with their own site store in Purchase & Inventory (ISiteStoreService); other modules see
// projects through IProjectLookup.
builder.Services.AddConstructionModule();
builder.Services.AddScoped<Erp.Modules.Construction.Services.IConstructionUserContext, Erp.Web.Services.WebConstructionUserContext>();
builder.Services.AddScoped<Erp.Core.Contracts.Inventory.ISiteStoreService, Erp.Modules.PurchaseInventory.Services.SiteStoreService>();
builder.Services.AddScoped<Erp.Modules.Construction.Services.IProjectService, Erp.Modules.Construction.Services.ProjectService>();
builder.Services.AddScoped<Erp.Core.Contracts.Construction.IProjectLookup, Erp.Modules.Construction.Services.ProjectLookup>();
// Site expenses post a draft journal to Accounting through IPurchaseAccountingGateway (project code as cost center).
builder.Services.AddScoped<Erp.Modules.Construction.Services.ISiteExpenseService, Erp.Modules.Construction.Services.SiteExpenseService>();
// Contractors: work orders, bills and payments (journals to Accounting through the same gateway; accounts in Construction settings).
builder.Services.AddScoped<Erp.Modules.Construction.Services.IContractorService, Erp.Modules.Construction.Services.ContractorService>();
// Salary sheets and staff advances; people come from HRM through IEmployeeLookup.
builder.Services.AddScoped<Erp.Core.Contracts.Hrm.IEmployeeLookup, Erp.Modules.HRM.Services.EmployeeLookup>();
builder.Services.AddScoped<Erp.Modules.Construction.Services.ISalaryService, Erp.Modules.Construction.Services.SalaryService>();
// Material register: what each site received, written by the site incharge (product names from IProductCatalogQuery).
builder.Services.AddScoped<Erp.Modules.Construction.Services.IMaterialRegisterService, Erp.Modules.Construction.Services.MaterialRegisterService>();
// Reports: material figures from Purchase & Inventory through IProjectMaterialReport.
builder.Services.AddScoped<Erp.Core.Contracts.Inventory.IProjectMaterialReport, Erp.Modules.PurchaseInventory.Services.ProjectMaterialReport>();
builder.Services.AddScoped<Erp.Modules.Construction.Services.IProjectReportService, Erp.Modules.Construction.Services.ProjectReportService>();
// Stakeholders: outside depositors, their monthly plans and entries (draft journals to Accounting through IPurchaseAccountingGateway),
// and the pages where a stakeholder sees only their own record.
builder.Services.AddStakeholdersModule();
builder.Services.AddScoped<Erp.Modules.Stakeholders.Services.IStakeholderUserContext, Erp.Web.Services.WebStakeholderUserContext>();
builder.Services.AddScoped<Erp.Modules.Stakeholders.Services.IStakeholderService, Erp.Modules.Stakeholders.Services.StakeholderService>();
builder.Services.AddScoped<Erp.Modules.Stakeholders.Services.IStakeholderEntryService, Erp.Modules.Stakeholders.Services.StakeholderEntryService>();
builder.Services.AddScoped<Erp.Modules.Stakeholders.Services.IStakeholderPortalService, Erp.Modules.Stakeholders.Services.StakeholderPortalService>();
// CRM customers -> Accounting parties. Accounting only sees CRM through Erp.Core contracts; ICrmCustomerQuery is optional.
builder.Services.AddSingleton(builder.Configuration.GetSection("Accounting").Get<Erp.Modules.Accounting.Services.AccountingOptions>()
                              ?? new Erp.Modules.Accounting.Services.AccountingOptions());
builder.Services.AddScoped<Erp.Modules.Accounting.Services.CustomerPartyService>();
builder.Services.AddScoped<Erp.Core.Contracts.Accounting.ICustomerPartyService>(sp => sp.GetRequiredService<Erp.Modules.Accounting.Services.CustomerPartyService>());
builder.Services.AddScoped<Erp.Modules.Accounting.Services.ICrmPartyImportService>(sp => sp.GetRequiredService<Erp.Modules.Accounting.Services.CustomerPartyService>());
builder.Services.AddScoped<Erp.Core.Contracts.Crm.ICrmIntegrationEventHandler<Erp.Core.Contracts.Crm.CompanyWonIntegrationEvent>, Erp.Modules.Accounting.Services.CompanyWonHandler>();
builder.Services.AddScoped<Erp.Core.Contracts.Crm.ICrmIntegrationEventHandler<Erp.Core.Contracts.Crm.CompanyUpdatedIntegrationEvent>, Erp.Modules.Accounting.Services.CompanyUpdatedHandler>();
builder.Services.AddHrmModule(builder.Configuration);   // services, calculator, clock, yearly background job
// ---- Generic repository ----
builder.Services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));

builder.Services.AddScoped<IHrmUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<ITpmUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<ICrmUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<IAccountingUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<Erp.Modules.PurchaseInventory.Repositories.IPurchaseInventoryUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<IHrmUnitOfWork>());
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<ITpmUnitOfWork>());
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<ICrmUnitOfWork>());
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<IAccountingUnitOfWork>());
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<Erp.Modules.PurchaseInventory.Repositories.IPurchaseInventoryUnitOfWork>());
builder.Services.AddScoped<Erp.Modules.Sales.Repositories.ISalesUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<Erp.Modules.Sales.Repositories.ISalesUnitOfWork>());
builder.Services.AddScoped<Erp.Modules.Construction.Repositories.IConstructionUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<Erp.Modules.Construction.Repositories.IConstructionUnitOfWork>());
builder.Services.AddScoped<Erp.Modules.Stakeholders.Repositories.IStakeholdersUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<Erp.Core.Interfaces.IUnitOfWork>(sp => sp.GetRequiredService<Erp.Modules.Stakeholders.Repositories.IStakeholdersUnitOfWork>());

builder.Services.AddScoped<IEmployeeService, EmployeeService>();
builder.Services.AddScoped<ICompanyService, CompanyService>();
builder.Services.AddScoped<IDesignationService, DesignationService>();
builder.Services.AddScoped<IDepartmentService, DepartmentService>();
builder.Services.AddScoped<IProjectItemService, ProjectItemService>();
builder.Services.AddScoped<IProjectTaskService, ProjectTaskService>();
builder.Services.AddScoped<ITaskRevisionService, TaskRevisionService>();
builder.Services.AddScoped<IFileStorageService, LocalFileStorageService>();
builder.Services.AddScoped<IMotherCompanyService, MotherCompanyService>();
builder.Services.AddScoped<ICrmCompanyService, CrmCompanyService>();
builder.Services.AddScoped<ICrmEventPublisher, CrmEventPublisher>();
builder.Services.AddScoped<Erp.Core.Contracts.Crm.ICrmCustomerQuery, CrmCustomerQuery>();
builder.Services.AddScoped<ICrmContactService, CrmContactService>();
builder.Services.AddScoped<IDomainService, DomainService>();
builder.Services.AddScoped<ICrmLookupService, DomainService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();


app.UseAuthentication();   // must come before UseAuthorization
app.UseAuthorization();

app.MapStaticAssets();

// Every page needs a signed-in user, unless it says [AllowAnonymous] (login, access denied, error). Static files stay open.
app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Employee}/{action=Index}/{id?}")
    .RequireAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .RequireAuthorization()
    .WithStaticAssets();

// IdentitySeeder Seed default roles/admin on startup. at fresh installation the software require a default user to create users.
using (var scope = app.Services.CreateScope())
{
    await Erp.Infrastructure.Seed.IdentitySeeder.SeedAsync(scope.ServiceProvider);
    await Erp.Infrastructure.Seed.AccountingSeeder.SeedAsync(scope.ServiceProvider);
    await Erp.Infrastructure.Seed.PurchaseInventorySeeder.SeedAsync(scope.ServiceProvider);
    await Erp.Infrastructure.Seed.SalesSeeder.SeedAsync(scope.ServiceProvider);
    await Erp.Infrastructure.Seed.ConstructionSeeder.SeedAsync(scope.ServiceProvider);
    await Erp.Infrastructure.Seed.StakeholdersSeeder.SeedAsync(scope.ServiceProvider);
}
app.Run();
