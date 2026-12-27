using Erp.Modules.Stakeholders.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Stakeholders.Data
{
    public static class StakeholdersModuleExtensions
    {
        public static void ApplyStakeholdersModule(this ModelBuilder builder)
            => builder.ApplyConfigurationsFromAssembly(typeof(StakeholdersModuleExtensions).Assembly);

        /// <summary>One authorization policy per permission. Repositories come from UnitOfWork; services are registered in Program.cs.</summary>
        public static IServiceCollection AddStakeholdersModule(this IServiceCollection services)
        {
            services.AddAuthorization(options =>
            {
                foreach (var permission in StakeholderPermissions.All)
                    options.AddPolicy(permission, policy => policy.RequireClaim(StakeholderPermissions.ClaimType, permission));
            });
            return services;
        }
    }
}
