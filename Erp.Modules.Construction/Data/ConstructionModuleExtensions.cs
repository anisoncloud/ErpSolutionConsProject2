using Erp.Modules.Construction.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Construction.Data
{
    public static class ConstructionModuleExtensions
    {
        public static void ApplyConstructionModule(this ModelBuilder builder)
            => builder.ApplyConfigurationsFromAssembly(typeof(ConstructionModuleExtensions).Assembly);

        /// <summary>One authorization policy per permission. Repositories come from UnitOfWork; services are registered in Program.cs.</summary>
        public static IServiceCollection AddConstructionModule(this IServiceCollection services)
        {
            services.AddAuthorization(options =>
            {
                void AnyOf(string name, params string[] permissions) =>
                    options.AddPolicy(name, policy => policy.RequireClaim(ConstructionPermissions.ClaimType, permissions));
                foreach (var permission in ConstructionPermissions.All) AnyOf(permission, permission);
                AnyOf(ConstructionPermissions.ReportView, ConstructionPermissions.ReportView, ConstructionPermissions.ProjectView);
                AnyOf(ConstructionPermissions.StaffReport, ConstructionPermissions.ProjectView, ConstructionPermissions.SalaryView);
                AnyOf(ConstructionPermissions.HeadList, ConstructionPermissions.ExpenseManage, ConstructionPermissions.SetupManage, ConstructionPermissions.ProjectView);
            });
            return services;
        }
    }
}
