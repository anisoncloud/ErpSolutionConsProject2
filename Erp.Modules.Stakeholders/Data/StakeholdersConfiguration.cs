using Erp.Modules.Stakeholders.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Stakeholders.Data
{
    public class StakeholdersConfiguration :
        IEntityTypeConfiguration<Stakeholder>,
        IEntityTypeConfiguration<StakeholderAccount>,
        IEntityTypeConfiguration<DepositPlan>,
        IEntityTypeConfiguration<StakeholderEntry>,
        IEntityTypeConfiguration<EntrySlip>,
        IEntityTypeConfiguration<StakeholderSequence>,
        IEntityTypeConfiguration<StakeholderSetting>
    {
        public const string Schema = "stk";

        public void Configure(EntityTypeBuilder<Stakeholder> b)
        {
            b.ToTable("Stakeholder", Schema);
            b.Property(x => x.Code).HasMaxLength(20).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Phone).HasMaxLength(30);
            b.Property(x => x.Email).HasMaxLength(100);
            b.Property(x => x.Address).HasMaxLength(300);
            b.Property(x => x.NationalId).HasMaxLength(30);
            b.Property(x => x.BankDetails).HasMaxLength(300);
            b.Property(x => x.NomineeName).HasMaxLength(150);
            b.Property(x => x.NomineeRelation).HasMaxLength(50);
            b.Property(x => x.NomineePhone).HasMaxLength(30);
            b.Property(x => x.Notes).HasMaxLength(500);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasIndex(x => x.UserId).IsUnique().HasFilter("[UserId] IS NOT NULL");
            b.HasMany(x => x.Accounts).WithOne(x => x.Stakeholder).HasForeignKey(x => x.StakeholderId).OnDelete(DeleteBehavior.Restrict);
            b.Navigation(x => x.Accounts).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<StakeholderAccount> b)
        {
            b.ToTable("Account", Schema);
            b.Property(x => x.Kind).HasConversion<int>();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => new { x.StakeholderId, x.Kind }).IsUnique();
            b.HasMany(x => x.Plans).WithOne().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Plans).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<DepositPlan> b)
        {
            b.ToTable("DepositPlan", Schema, t => t.HasCheckConstraint("CK_DepositPlan_Amount", "[MonthlyAmount] > 0 AND [DueDay] BETWEEN 1 AND 28"));
            b.Property(x => x.MonthlyAmount).HasPrecision(18, 2);
            b.Property(x => x.StartMonth).HasColumnType("date");
            b.Property(x => x.EndMonth).HasColumnType("date");
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
        }

        public void Configure(EntityTypeBuilder<StakeholderEntry> b)
        {
            b.ToTable("Entry", Schema, t => t.HasCheckConstraint("CK_Entry_Amount", "[Amount] > 0"));
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Type).HasConversion<int>();
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.Method).HasConversion<int>();
            b.Property(x => x.Use).HasConversion<int>();
            b.Property(x => x.EntryDate).HasColumnType("date");
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.AccountCode).HasMaxLength(50).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(100);
            b.Property(x => x.Notes).HasMaxLength(300);
            b.Property(x => x.MonthList).HasMaxLength(500);
            b.Property(x => x.PostedBy).HasMaxLength(256);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.ReversalReason).HasMaxLength(300);
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.Signed);
            b.Ignore(x => x.IsForDues);
            b.Ignore(x => x.Months);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.AccountId, x.Status });
            b.HasIndex(x => x.EntryDate);
            // One live opening balance per account, whatever two people do at the same moment.
            b.HasIndex(x => x.AccountId, "IX_Entry_Opening").IsUnique().HasFilter("[Type] = 1 AND [Status] IN (1, 2)");
            b.HasOne<StakeholderAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Stakeholder>().WithMany().HasForeignKey(x => x.StakeholderId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<EntrySlip> b)
        {
            b.ToTable("EntrySlip", Schema);
            b.Property(x => x.FileName).HasMaxLength(100).IsRequired();
            b.Property(x => x.ContentType).HasMaxLength(50).IsRequired();
            b.Property(x => x.Content).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.HasIndex(x => x.EntryId).IsUnique();
            b.HasOne<StakeholderEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<StakeholderSequence> b)
        {
            b.ToTable("Sequence", Schema);
            b.Property(x => x.Key).HasMaxLength(10).IsRequired();
            b.HasIndex(x => new { x.Key, x.Year }).IsUnique();
            b.Property(x => x.LastNumber).IsConcurrencyToken();
        }

        public void Configure(EntityTypeBuilder<StakeholderSetting> b)
        {
            b.ToTable("Setting", Schema);
            b.Property(x => x.DepositAccount).HasMaxLength(50);
            b.Property(x => x.OpeningAccount).HasMaxLength(50);
            b.Property(x => x.ReceiptHeading).HasMaxLength(150);
        }
    }
}
