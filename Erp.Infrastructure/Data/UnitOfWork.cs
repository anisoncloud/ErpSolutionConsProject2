using Erp.Core.Interfaces;
using Erp.Infrastructure.Repositories.Accounting;
using Erp.Infrastructure.Repositories.CRM;
using Erp.Infrastructure.Repositories.Generic;
using Erp.Infrastructure.Repositories.HRM;
using Erp.Infrastructure.Repositories.TPM;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Repositories;
using Erp.Modules.CRM.Repositories;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.Repositories;
using Erp.Modules.PurchaseInventory.Repositories;
using Erp.Modules.Sales.Repositories;
using Erp.Modules.TPM.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Text;

namespace Erp.Infrastructure.Data
{
    public class UnitOfWork : IHrmUnitOfWork, ITpmUnitOfWork, ICrmUnitOfWork, IAccountingUnitOfWork, IPurchaseInventoryUnitOfWork, ISalesUnitOfWork,
        Erp.Modules.Construction.Repositories.IConstructionUnitOfWork, Erp.Modules.Stakeholders.Repositories.IStakeholdersUnitOfWork, IDisposable
    {
        private readonly AppDbContext _context;
        private IDbContextTransaction? _transaction;
        public IDesignationRepository Designations { get; }
        public IDepartmentRepository Departments { get; }
        public IEmployeeRepository Employees { get; }
        public ICompanyRepository Companies { get; }
        public IProjectItemRepository ProjectItems { get; }
        public IProjectTaskRepository ProjectTasks { get; }
        public ITaskRevisionRepository TaskRevisions { get; }
        public IMotherCompanyRepository MotherCompanys { get; }
        public ICrmCompanyRepository CrmCompanies { get; }
        public ICrmContactRepository CrmContacts { get; }
        public IDomainRepository Domains {  get; }

        private ILeavePolicyRepository? _leavePolicies;
        private ILeaveEntitlementRepository? _leaveEntitlements;
        private ILeaveApplicationRepository? _leaveApplications;
        private IHolidayRepository? _holidays;
        private IGenericRepository<CompensationGrant>? _compensationGrants;
        private IAccountRepository? _accounts;
        private IFiscalYearRepository? _fiscalYears;
        private IFiscalPeriodRepository? _fiscalPeriods;
        private IAuditLogRepository? _auditLogs;
        private IVoucherRepository? _vouchers;
        private IGenericRepository<VoucherSequence>? _voucherSequences;
        private IGenericRepository<TaxCode>? _taxCodes;
        public IGenericRepository<TaxCode> TaxCodes => _taxCodes ??= new GenericRepository<TaxCode>(_context);
        private IGenericRepository<BankAccount>? _bankAccounts;
        private IGenericRepository<BankStatement>? _bankStatements;
        private IGenericRepository<BankStatementLine>? _bankLines;
        private IGenericRepository<BankMatch>? _bankMatches;
        private IGenericRepository<Cheque>? _cheques;
        private IGenericRepository<BankReconciliation>? _bankReconciliations;
        public IGenericRepository<BankAccount> BankAccounts => _bankAccounts ??= new GenericRepository<BankAccount>(_context);
        public IGenericRepository<BankStatement> BankStatements => _bankStatements ??= new GenericRepository<BankStatement>(_context);
        public IGenericRepository<BankStatementLine> BankLines => _bankLines ??= new GenericRepository<BankStatementLine>(_context);
        public IGenericRepository<BankMatch> BankMatches => _bankMatches ??= new GenericRepository<BankMatch>(_context);
        public IGenericRepository<Cheque> Cheques => _cheques ??= new GenericRepository<Cheque>(_context);
        public IGenericRepository<BankReconciliation> BankReconciliations => _bankReconciliations ??= new GenericRepository<BankReconciliation>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.UnitOfMeasure>? _piUnits;
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.ProductCategory>? _piCategories;
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Product>? _piProducts;
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.ProductPrice>? _piPrices;
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierProduct>? _piSupplierProducts;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.UnitOfMeasure> UnitsOfMeasure => _piUnits ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.UnitOfMeasure>(_context);
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.ProductCategory> ProductCategories => _piCategories ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.ProductCategory>(_context);
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Product> Products => _piProducts ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.Product>(_context);
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.ProductPrice> ProductPrices => _piPrices ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.ProductPrice>(_context);
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierProduct> SupplierProducts => _piSupplierProducts ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierProduct>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Rfq>? _piRfqs;
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PiSequence>? _piSequences;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Rfq> Rfqs => _piRfqs ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.Rfq>(_context);
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PiSequence> PiSequences => _piSequences ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.PiSequence>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PurchaseRequisition>? _piRequisitions;
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PurchaseOrder>? _piOrders;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PurchaseRequisition> Requisitions => _piRequisitions ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.PurchaseRequisition>(_context);
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PurchaseOrder> PurchaseOrders => _piOrders ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.PurchaseOrder>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Warehouse>? _piWarehouses;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Warehouse> Warehouses => _piWarehouses ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.Warehouse>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.GoodsReceipt>? _piReceipts;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.GoodsReceipt> GoodsReceipts => _piReceipts ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.GoodsReceipt>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockBalance>? _piBalances;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockBalance> StockBalances => _piBalances ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.StockBalance>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockMovement>? _piMovements;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockMovement> StockMovements => _piMovements ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.StockMovement>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockIssue>? _piIssues;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockIssue> StockIssues => _piIssues ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.StockIssue>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockAdjustment>? _piAdjustments;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.StockAdjustment> StockAdjustments => _piAdjustments ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.StockAdjustment>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierInvoice>? _piInvoices;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierInvoice> SupplierInvoices => _piInvoices ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierInvoice>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierPayment>? _piPayments;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierPayment> SupplierPayments => _piPayments ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.SupplierPayment>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Supplier>? _piSuppliers;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.Supplier> Suppliers => _piSuppliers ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.Supplier>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PostingSettings>? _piSettings;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.PostingSettings> PostingSettings => _piSettings ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.PostingSettings>(_context);
        private IGenericRepository<Erp.Modules.PurchaseInventory.Entities.DirectPurchase>? _piDirectPurchases;
        public IGenericRepository<Erp.Modules.PurchaseInventory.Entities.DirectPurchase> DirectPurchases => _piDirectPurchases ??= new GenericRepository<Erp.Modules.PurchaseInventory.Entities.DirectPurchase>(_context);
        // ---- Construction ----
        private IGenericRepository<Erp.Modules.Construction.Entities.Project>? _conProjects;
        public IGenericRepository<Erp.Modules.Construction.Entities.Project> Projects => _conProjects ??= new GenericRepository<Erp.Modules.Construction.Entities.Project>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.ExpenseHead>? _conHeads;
        public IGenericRepository<Erp.Modules.Construction.Entities.ExpenseHead> ExpenseHeads => _conHeads ??= new GenericRepository<Erp.Modules.Construction.Entities.ExpenseHead>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.SiteExpense>? _conExpenses;
        public IGenericRepository<Erp.Modules.Construction.Entities.SiteExpense> SiteExpenses => _conExpenses ??= new GenericRepository<Erp.Modules.Construction.Entities.SiteExpense>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.ConstructionSequence>? _conSequences;
        public IGenericRepository<Erp.Modules.Construction.Entities.ConstructionSequence> ConstructionSequences => _conSequences ??= new GenericRepository<Erp.Modules.Construction.Entities.ConstructionSequence>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.Contractor>? _conContractors;
        public IGenericRepository<Erp.Modules.Construction.Entities.Contractor> Contractors => _conContractors ??= new GenericRepository<Erp.Modules.Construction.Entities.Contractor>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.ContractorWorkOrder>? _conContractorWorkOrders;
        public IGenericRepository<Erp.Modules.Construction.Entities.ContractorWorkOrder> ContractorWorkOrders => _conContractorWorkOrders ??= new GenericRepository<Erp.Modules.Construction.Entities.ContractorWorkOrder>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.ContractorTransaction>? _conContractorTransactions;
        public IGenericRepository<Erp.Modules.Construction.Entities.ContractorTransaction> ContractorTransactions => _conContractorTransactions ??= new GenericRepository<Erp.Modules.Construction.Entities.ContractorTransaction>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.ConstructionSetting>? _conConstructionSettings;
        public IGenericRepository<Erp.Modules.Construction.Entities.ConstructionSetting> ConstructionSettings => _conConstructionSettings ??= new GenericRepository<Erp.Modules.Construction.Entities.ConstructionSetting>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.SalarySheet>? _conSalarySheets;
        public IGenericRepository<Erp.Modules.Construction.Entities.SalarySheet> SalarySheets => _conSalarySheets ??= new GenericRepository<Erp.Modules.Construction.Entities.SalarySheet>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.StaffAdvance>? _conStaffAdvances;
        public IGenericRepository<Erp.Modules.Construction.Entities.StaffAdvance> StaffAdvances => _conStaffAdvances ??= new GenericRepository<Erp.Modules.Construction.Entities.StaffAdvance>(_context);
        private IGenericRepository<Erp.Modules.Construction.Entities.MaterialRegister>? _conMaterialRegisters;
        public IGenericRepository<Erp.Modules.Construction.Entities.MaterialRegister> MaterialRegisters => _conMaterialRegisters ??= new GenericRepository<Erp.Modules.Construction.Entities.MaterialRegister>(_context);
        // ---- Stakeholders ----
        private IGenericRepository<Erp.Modules.Stakeholders.Entities.Stakeholder>? _stkStakeholders;
        public IGenericRepository<Erp.Modules.Stakeholders.Entities.Stakeholder> Stakeholders => _stkStakeholders ??= new GenericRepository<Erp.Modules.Stakeholders.Entities.Stakeholder>(_context);
        private IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderAccount>? _stkStakeholderAccounts;
        public IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderAccount> StakeholderAccounts => _stkStakeholderAccounts ??= new GenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderAccount>(_context);
        private IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderEntry>? _stkStakeholderEntries;
        public IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderEntry> StakeholderEntries => _stkStakeholderEntries ??= new GenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderEntry>(_context);
        private IGenericRepository<Erp.Modules.Stakeholders.Entities.EntrySlip>? _stkEntrySlips;
        public IGenericRepository<Erp.Modules.Stakeholders.Entities.EntrySlip> EntrySlips => _stkEntrySlips ??= new GenericRepository<Erp.Modules.Stakeholders.Entities.EntrySlip>(_context);
        private IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderSequence>? _stkStakeholderSequences;
        public IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderSequence> StakeholderSequences => _stkStakeholderSequences ??= new GenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderSequence>(_context);
        private IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderSetting>? _stkStakeholderSettings;
        public IGenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderSetting> StakeholderSettings => _stkStakeholderSettings ??= new GenericRepository<Erp.Modules.Stakeholders.Entities.StakeholderSetting>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.SalesSettings>? _salesSettings;
        private IGenericRepository<Erp.Modules.Sales.Entities.SalesSequence>? _salesSequences;
        public IGenericRepository<Erp.Modules.Sales.Entities.SalesSettings> SalesSettings => _salesSettings ??= new GenericRepository<Erp.Modules.Sales.Entities.SalesSettings>(_context);
        public IGenericRepository<Erp.Modules.Sales.Entities.SalesSequence> SalesSequences => _salesSequences ??= new GenericRepository<Erp.Modules.Sales.Entities.SalesSequence>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.Customer>? _salesCustomers;
        public IGenericRepository<Erp.Modules.Sales.Entities.Customer> Customers => _salesCustomers ??= new GenericRepository<Erp.Modules.Sales.Entities.Customer>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.CustomerPrice>? _salesCustomerPrices;
        public IGenericRepository<Erp.Modules.Sales.Entities.CustomerPrice> CustomerPrices => _salesCustomerPrices ??= new GenericRepository<Erp.Modules.Sales.Entities.CustomerPrice>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.Quotation>? _salesQuotations;
        private IGenericRepository<Erp.Modules.Sales.Entities.SalesOrder>? _salesOrders;
        public IGenericRepository<Erp.Modules.Sales.Entities.Quotation> Quotations => _salesQuotations ??= new GenericRepository<Erp.Modules.Sales.Entities.Quotation>(_context);
        public IGenericRepository<Erp.Modules.Sales.Entities.SalesOrder> SalesOrders => _salesOrders ??= new GenericRepository<Erp.Modules.Sales.Entities.SalesOrder>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.Delivery>? _salesDeliveries;
        public IGenericRepository<Erp.Modules.Sales.Entities.Delivery> Deliveries => _salesDeliveries ??= new GenericRepository<Erp.Modules.Sales.Entities.Delivery>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.SalesInvoice>? _salesInvoices;
        public IGenericRepository<Erp.Modules.Sales.Entities.SalesInvoice> SalesInvoices => _salesInvoices ??= new GenericRepository<Erp.Modules.Sales.Entities.SalesInvoice>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.CustomerReceipt>? _customerReceipts;
        public IGenericRepository<Erp.Modules.Sales.Entities.CustomerReceipt> CustomerReceipts => _customerReceipts ??= new GenericRepository<Erp.Modules.Sales.Entities.CustomerReceipt>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.SalesReturn>? _salesReturns;
        public IGenericRepository<Erp.Modules.Sales.Entities.SalesReturn> SalesReturns => _salesReturns ??= new GenericRepository<Erp.Modules.Sales.Entities.SalesReturn>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.CreditNote>? _creditNotes;
        public IGenericRepository<Erp.Modules.Sales.Entities.CreditNote> CreditNotes => _creditNotes ??= new GenericRepository<Erp.Modules.Sales.Entities.CreditNote>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.PosTerminal>? _posTerminals;
        public IGenericRepository<Erp.Modules.Sales.Entities.PosTerminal> PosTerminals => _posTerminals ??= new GenericRepository<Erp.Modules.Sales.Entities.PosTerminal>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.PosSession>? _posSessions;
        public IGenericRepository<Erp.Modules.Sales.Entities.PosSession> PosSessions => _posSessions ??= new GenericRepository<Erp.Modules.Sales.Entities.PosSession>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.PosSale>? _posSales;
        public IGenericRepository<Erp.Modules.Sales.Entities.PosSale> PosSales => _posSales ??= new GenericRepository<Erp.Modules.Sales.Entities.PosSale>(_context);
        private IGenericRepository<Erp.Modules.Sales.Entities.PosReturn>? _posReturns;
        public IGenericRepository<Erp.Modules.Sales.Entities.PosReturn> PosReturns => _posReturns ??= new GenericRepository<Erp.Modules.Sales.Entities.PosReturn>(_context);
        private IPartyRepository? _parties;
        private IOpenItemRepository? _openItems;
        private IGenericRepository<Allocation>? _allocations;
        public IPartyRepository Parties => _parties ??= new PartyRepository(_context);
        public IOpenItemRepository OpenItems => _openItems ??= new OpenItemRepository(_context);
        public IGenericRepository<Allocation> Allocations => _allocations ??= new GenericRepository<Allocation>(_context);
        private ILedgerRepository? _ledgerEntries;
        private IGenericRepository<ApprovalRecord>? _approvalRecords;
        public IGenericRepository<VoucherSequence> VoucherSequences => _voucherSequences ??= new GenericRepository<VoucherSequence>(_context);
        public ILedgerRepository LedgerEntries => _ledgerEntries ??= new LedgerRepository(_context);
        public IGenericRepository<ApprovalRecord> ApprovalRecords => _approvalRecords ??= new GenericRepository<ApprovalRecord>(_context);
        public IVoucherRepository Vouchers => _vouchers ??= new VoucherRepository(_context);
        public IAccountRepository Accounts => _accounts ??= new AccountRepository(_context);
        public IFiscalYearRepository FiscalYears => _fiscalYears ??= new FiscalYearRepository(_context);
        public IFiscalPeriodRepository FiscalPeriods => _fiscalPeriods ??= new FiscalPeriodRepository(_context);
        public IAuditLogRepository AuditLogs => _auditLogs ??= new AuditLogRepository(_context);
        public UnitOfWork(AppDbContext context)
        {
            _context = context;
            Designations = new DesignationRepository(context);
            Departments = new DepartmentRepository(context);
            Employees = new EmployeeRepository(context);
            Companies = new CompanyRepository(context);
            ProjectItems = new ProjectItemRepository(context);
            ProjectTasks = new ProjectTaskRepository(context);
            TaskRevisions = new TaskRevisionRepository(context);
            MotherCompanys = new MotherCompanyRepository(context);
            CrmCompanies = new CrmCompanyRepository(context);
            CrmContacts = new CrmContactRepository(context);
            Domains = new DomainRepository(context);
        }
        public ILeavePolicyRepository LeavePolicies => _leavePolicies ??= new LeavePolicyRepository(_context);
        public ILeaveEntitlementRepository LeaveEntitlements => _leaveEntitlements ??= new LeaveEntitlementRepository(_context);
        public ILeaveApplicationRepository LeaveApplications => _leaveApplications ??= new LeaveApplicationRepository(_context);
        public IHolidayRepository Holidays => _holidays ??= new HolidayRepository(_context);
        public IGenericRepository<CompensationGrant> CompensationGrants => _compensationGrants ??= new GenericRepository<CompensationGrant>(_context);
        public Task<int> SaveChangesAsync()
        {
            return _context.SaveChangesAsync();
        }

        public async Task BeginTransactionAsync()
        {
            _transaction = await _context.Database.BeginTransactionAsync();
        }

        public async Task CommitTransactionAsync()
        {
            try
            {
                await _context.SaveChangesAsync();
                if (_transaction != null)
                {
                    await _transaction.CommitAsync();
                }
            }
            catch
            {

                await RollbackTransactionAsync();
                throw;
            }
            finally
            {
                if (_transaction != null)
                {
                    await _transaction.DisposeAsync();
                    _transaction = null;
                }
            }
        }

        public async Task RollbackTransactionAsync()
        {
            if (_transaction != null)
            {
                await _transaction.RollbackAsync();
                await _transaction.DisposeAsync();
                _transaction = null;
            }
        }
        /// <summary>
        /// Preferred entry point for any multi-repository or cross-module write.
        /// Uses EF Core's execution strategy so this remains correct even if
        /// EnableRetryOnFailure() is later turned on for SqlServer — a raw
        /// BeginTransaction() call would throw under a retrying strategy.
        /// </summary>
        public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> operation)
        {
            var strategy = _context.Database.CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    var result = await operation();
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                    return result;
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            });
        }

        public async Task ExecuteInTransactionAsync(Func<Task> operation)
        {
            await ExecuteInTransactionAsync(async () =>
            {
                await operation();
                return true; // discarded — this overload just needs the transaction wrapper
            });
        }

        public void Dispose()
        {
            _transaction?.Dispose();
        }
    }
}
