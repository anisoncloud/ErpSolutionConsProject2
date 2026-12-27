using Erp.Core.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Text;
using Erp.Modules.HRM.Entities;
using Erp.Modules.HRM.Data;
using Microsoft.CodeAnalysis;
using Erp.Modules.PurchaseInventory.Data;
using Erp.Modules.TPM.Data;
using Erp.Modules.TPM.Entities;
using Erp.Modules.CRM.Data;
using Erp.Modules.Accounting.Data;
using Erp.Modules.Sales.Data;
using Erp.Modules.Construction.Data;
using Erp.Modules.Stakeholders.Data;

namespace Erp.Infrastructure.Data
{
    public class AppDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid,
        IdentityUserClaim<Guid>, IdentityUserRole<Guid>, IdentityUserLogin<Guid>,
        IdentityRoleClaim<Guid>, IdentityUserToken<Guid>>
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) 
        { 
        
        }
        public DbSet<Department> Departments { get; set; }
        public DbSet<Designation> Designations { get; set; }
        public DbSet<Employee> Employees { get; set; }
        public DbSet<Company> Companies { get; set; }
        public DbSet<EmployeeAttendance> EmployeeAttendances { get; set; }
        public DbSet<ProjectItem> ProjectItems { get; set; }
        public DbSet<ProjectTask> ProjectTasks { get; set; }
        public DbSet<TaskRevision> TaskRevisions { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<ApplicationUser>(e => e.ToTable("Users", "identity"));
            builder.Entity<ApplicationRole>(e => e.ToTable("Roles", "identity"));
            builder.Entity<IdentityUserRole<Guid>>(e => e.ToTable("UserRoles", "identity"));
            builder.Entity<IdentityUserClaim<Guid>>(e => e.ToTable("UserClaims", "identity"));
            builder.Entity<IdentityUserLogin<Guid>>(e => e.ToTable("UserLogins", "identity"));
            builder.Entity<IdentityRoleClaim<Guid>>(e => e.ToTable("RoleClaims", "identity"));
            builder.Entity<IdentityUserToken<Guid>>(e => e.ToTable("UserTokens", "identity"));
            builder.Entity<SecurityEvent>(e =>
            {
                e.ToTable("SecurityEvents", "identity");
                e.Property(x => x.Type).HasMaxLength(40).IsRequired();
                e.Property(x => x.Actor).HasMaxLength(256);
                e.Property(x => x.TargetUser).HasMaxLength(256);
                e.Property(x => x.TargetRole).HasMaxLength(256);
                e.Property(x => x.Details).HasMaxLength(2000);
                e.Property(x => x.IpAddress).HasMaxLength(64);
                e.HasIndex(x => x.At);
                e.HasIndex(x => x.Actor);
                e.HasIndex(x => x.TargetUser);
            });
            

            // ---- Module entities -> their own schema ----
            
            builder.ApplyHrmModule();
            builder.ApplyTpmModule();
            builder.ApplyCrmModule();
            builder.ApplyAccountingModule();
            builder.ApplyPurchaseInventoryModule();
            builder.ApplySalesModule();
            builder.ApplyConstructionModule();
            builder.ApplyStakeholdersModule();
        }
    }    

}
