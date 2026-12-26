using Erp.Core.Interfaces;
using Erp.Modules.Construction.Entities;

namespace Erp.Modules.Construction.Repositories
{
    public interface IConstructionUnitOfWork : IUnitOfWork
    {
        IGenericRepository<Project> Projects { get; }
        IGenericRepository<ExpenseHead> ExpenseHeads { get; }
        IGenericRepository<SiteExpense> SiteExpenses { get; }
        IGenericRepository<ConstructionSequence> ConstructionSequences { get; }
        IGenericRepository<Contractor> Contractors { get; }
        IGenericRepository<ContractorWorkOrder> ContractorWorkOrders { get; }
        IGenericRepository<ContractorTransaction> ContractorTransactions { get; }
        IGenericRepository<ConstructionSetting> ConstructionSettings { get; }
        IGenericRepository<SalarySheet> SalarySheets { get; }
        IGenericRepository<StaffAdvance> StaffAdvances { get; }
        IGenericRepository<MaterialRegister> MaterialRegisters { get; }
    }
}
