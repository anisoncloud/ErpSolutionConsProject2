using Erp.Infrastructure.Data;
using Erp.Modules.Accounting.Entities;
using Erp.Modules.Accounting.Enums;
using Erp.Modules.Accounting.Services;
using Erp.Modules.Stakeholders.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Seed
{
    /// <summary>
    /// Idempotent. While the module has no settings: adds an ordinary (not control) "Stakeholder Deposits" liability account, or takes
    /// the one of that name, and points the settings at it. The other side of opening balances is left for the accountant to choose.
    /// </summary>
    public static class StakeholdersSeeder
    {
        public const string DepositAccount = "Stakeholder Deposits";

        public static async Task SeedAsync(IServiceProvider services)
        {
            var db = services.GetRequiredService<AppDbContext>();
            if (await db.Set<StakeholderSetting>().AnyAsync()) return;
            var accounts = await db.Set<Account>().Where(a => !a.IsDeleted).ToListAsync();
            var deposits = accounts.FirstOrDefault(a => a.CanReceivePostings && !a.IsControlAccount && a.AccountType == AccountType.Liability && a.Name == DepositAccount);
            if (deposits is null)
            {
                var parent = accounts.FirstOrDefault(a => a.AccountType == AccountType.Liability && a.IsGroup && a.Name == "Current Liabilities")
                             ?? accounts.FirstOrDefault(a => a.ParentId == null && a.AccountType == AccountType.Liability && a.IsGroup);
                if (parent is null) return;   // no chart yet
                var code = AccountCodePolicy.SuggestNext(parent, accounts.Where(a => a.ParentId == parent.Id).Select(a => a.Code));
                deposits = Account.CreateChild(parent, code, DepositAccount, isGroup: false);
                db.Set<Account>().Add(deposits);
            }
            db.Set<StakeholderSetting>().Add(new StakeholderSetting { DepositAccount = deposits.Code, CreatedBy = "seed" });
            await db.SaveChangesAsync();
        }
    }
}
