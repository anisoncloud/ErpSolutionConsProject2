using Erp.Core.Interfaces;
using Erp.Modules.Stakeholders.Entities;

namespace Erp.Modules.Stakeholders.Repositories
{
    public interface IStakeholdersUnitOfWork : IUnitOfWork
    {
        IGenericRepository<Stakeholder> Stakeholders { get; }
        IGenericRepository<StakeholderAccount> StakeholderAccounts { get; }
        IGenericRepository<StakeholderEntry> StakeholderEntries { get; }
        IGenericRepository<EntrySlip> EntrySlips { get; }
        IGenericRepository<StakeholderSequence> StakeholderSequences { get; }
        IGenericRepository<StakeholderSetting> StakeholderSettings { get; }
    }
}
