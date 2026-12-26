using Erp.Modules.Construction.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Construction.Data
{
    public class ConstructionConfiguration :
        IEntityTypeConfiguration<Project>,
        IEntityTypeConfiguration<ExpenseHead>,
        IEntityTypeConfiguration<SiteExpense>,
        IEntityTypeConfiguration<SiteExpenseLine>,
        IEntityTypeConfiguration<ConstructionSequence>,
        IEntityTypeConfiguration<Contractor>,
        IEntityTypeConfiguration<ContractorWorkOrder>,
        IEntityTypeConfiguration<ContractorTransaction>,
        IEntityTypeConfiguration<ConstructionSetting>,
        IEntityTypeConfiguration<SalarySheet>,
        IEntityTypeConfiguration<SalarySheetLine>,
        IEntityTypeConfiguration<StaffAdvance>,
        IEntityTypeConfiguration<MaterialRegister>,
        IEntityTypeConfiguration<MaterialRegisterLine>
    {
        public const string Schema = "con";

        public void Configure(EntityTypeBuilder<Project> b)
        {
            b.ToTable("Project", Schema, t => t.HasCheckConstraint("CK_Project_Budget", "[Budget] >= 0"));
            b.Property(x => x.Code).HasMaxLength(Project.CodeMax).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300);
            b.Property(x => x.ClientName).HasMaxLength(150);
            b.Property(x => x.Budget).HasPrecision(18, 2);
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.IsOpen);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.WarehouseId).IsUnique().HasFilter("[WarehouseId] IS NOT NULL AND [IsDeleted] = 0");
        }

        public void Configure(EntityTypeBuilder<ExpenseHead> b)
        {
            b.ToTable("ExpenseHead", Schema);
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.AccountCode).HasMaxLength(50).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.HasIndex(x => x.Name).IsUnique().HasFilter("[IsDeleted] = 0");
        }

        public void Configure(EntityTypeBuilder<SiteExpense> b)
        {
            b.ToTable("SiteExpense", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.PaymentAccountCode).HasMaxLength(50).IsRequired();
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.Total);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.ProjectId, x.ExpenseDate });
            b.HasIndex(x => x.Status);
            b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ExpenseId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<SiteExpenseLine> b)
        {
            b.ToTable("SiteExpenseLine", Schema, t => t.HasCheckConstraint("CK_SiteExpenseLine_Amount", "[Amount] > 0"));
            b.Property(x => x.PaidTo).HasMaxLength(150);
            b.Property(x => x.Description).HasMaxLength(300);
            b.Property(x => x.Unit).HasMaxLength(20);
            b.Property(x => x.Quantity).HasPrecision(18, 2);
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.HasIndex(x => x.ExpenseHeadId);
            b.HasOne<ExpenseHead>().WithMany().HasForeignKey(x => x.ExpenseHeadId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<MaterialRegister> b)
        {
            b.ToTable("MaterialRegister", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.SupplierName).HasMaxLength(150);
            b.Property(x => x.ChallanNo).HasMaxLength(50);
            b.Property(x => x.VehicleNo).HasMaxLength(50);
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.EntryReference).HasMaxLength(100);
            b.Property(x => x.EnteredBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.ProjectId, x.ReceivedDate });
            b.HasIndex(x => x.ReceivedDate);
            b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.RegisterId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<MaterialRegisterLine> b)
        {
            b.ToTable("MaterialRegisterLine", Schema, t => t.HasCheckConstraint("CK_MaterialRegisterLine_Quantity", "[Quantity] > 0"));
            b.Property(x => x.MaterialName).HasMaxLength(200).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(18, 3);
            b.Property(x => x.Unit).HasMaxLength(20).IsRequired();
            b.Property(x => x.Remarks).HasMaxLength(300);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.HasIndex(x => x.ProductId);
        }

        public void Configure(EntityTypeBuilder<ConstructionSequence> b)
        {
            b.ToTable("Sequence", Schema);
            b.Property(x => x.Key).HasMaxLength(20).IsRequired();
            b.HasIndex(x => new { x.Key, x.Year }).IsUnique();
        }

        public void Configure(EntityTypeBuilder<Contractor> b)
        {
            b.ToTable("Contractor", Schema);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Trade).HasMaxLength(100);
            b.Property(x => x.Phone).HasMaxLength(30);
            b.Property(x => x.NationalId).HasMaxLength(30);
            b.Property(x => x.Address).HasMaxLength(300);
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.HasIndex(x => x.Code).IsUnique();
            b.HasIndex(x => x.Name);
        }

        public void Configure(EntityTypeBuilder<ContractorWorkOrder> b)
        {
            b.ToTable("ContractorWorkOrder", Schema, t => t.HasCheckConstraint("CK_ContractorWorkOrder_Agreed", "[AgreedAmount] >= 0"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.WorkArea).HasMaxLength(100);
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.AgreedAmount).HasPrecision(18, 2);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.ProjectId);
            b.HasIndex(x => x.ContractorId);
            b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Contractor>().WithMany().HasForeignKey(x => x.ContractorId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<ContractorTransaction> b)
        {
            b.ToTable("ContractorTransaction", Schema, t => t.HasCheckConstraint("CK_ContractorTransaction_Amount", "[Amount] > 0"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.PaymentAccountCode).HasMaxLength(50);
            b.Property(x => x.Reference).HasMaxLength(50);
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.Kind).HasConversion<int>();
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.WorkOrderId, x.Status });
            b.HasOne<ContractorWorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<ConstructionSetting> b)
        {
            b.ToTable("Setting", Schema);
            b.Property(x => x.ContractorCostAccount).HasMaxLength(50);
            b.Property(x => x.ContractorPayableAccount).HasMaxLength(50);
            b.Property(x => x.SalaryAccount).HasMaxLength(50);
            b.Property(x => x.StaffAdvanceAccount).HasMaxLength(50);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
        }

        public void Configure(EntityTypeBuilder<SalarySheet> b)
        {
            b.ToTable("SalarySheet", Schema, t => t.HasCheckConstraint("CK_SalarySheet_Month", "[Month] BETWEEN 1 AND 12"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.PaymentAccountCode).HasMaxLength(50).IsRequired();
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.Gross);
            b.Ignore(x => x.AdvanceDeducted);
            b.Ignore(x => x.OtherDeducted);
            b.Ignore(x => x.Net);
            b.Ignore(x => x.Period);
            b.HasIndex(x => x.Number).IsUnique();
            // One live (draft or posted) sheet per project and month.
            b.HasIndex(x => new { x.ProjectId, x.Year, x.Month }).IsUnique().HasFilter("[Status] IN (1, 2) AND [IsDeleted] = 0");
            b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SheetId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<SalarySheetLine> b)
        {
            b.ToTable("SalarySheetLine", Schema, t => t.HasCheckConstraint("CK_SalarySheetLine_Net", "[Net] = [Gross] - [AdvanceDeduction] - [OtherDeduction] AND [Net] >= 0"));
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Designation).HasMaxLength(100);
            b.Property(x => x.Remarks).HasMaxLength(200);
            foreach (var p in new[] { nameof(SalarySheetLine.Gross), nameof(SalarySheetLine.AdvanceDeduction), nameof(SalarySheetLine.OtherDeduction), nameof(SalarySheetLine.Net) })
                b.Property(p).HasPrecision(18, 2);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.HasIndex(x => x.EmployeeId);
        }

        public void Configure(EntityTypeBuilder<StaffAdvance> b)
        {
            b.ToTable("StaffAdvance", Schema, t => t.HasCheckConstraint("CK_StaffAdvance_Amount", "[Amount] > 0"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.PaymentAccountCode).HasMaxLength(50).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(300);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.EmployeeId);
            b.HasIndex(x => x.ProjectId);
            b.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
