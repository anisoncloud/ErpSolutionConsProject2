using Erp.Modules.PurchaseInventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.PurchaseInventory.Data
{
    public class PurchasingConfiguration :
        IEntityTypeConfiguration<PurchaseRequisition>,
        IEntityTypeConfiguration<RequisitionLine>,
        IEntityTypeConfiguration<PurchaseOrder>,
        IEntityTypeConfiguration<PurchaseOrderLine>
    {
        private const string Schema = PurchaseInventoryConfiguration.Schema;

        public void Configure(EntityTypeBuilder<PurchaseRequisition> b)
        {
            b.ToTable("PurchaseRequisition", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.Title).HasMaxLength(150).IsRequired();
            b.Property(x => x.Department).HasMaxLength(100);
            b.Property(x => x.Purpose).HasMaxLength(500);
            b.Property(x => x.ApprovedBy).HasMaxLength(256);
            b.Property(x => x.RejectionReason).HasMaxLength(300);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.Status);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.RequisitionId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<RequisitionLine> b)
        {
            b.ToTable("RequisitionLine", Schema);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.OrderedQuantity).HasPrecision(18, 4);
            b.Property(x => x.Note).HasMaxLength(300);
            b.Ignore(x => x.RemainingQuantity);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        }

        public void Configure(EntityTypeBuilder<PurchaseOrder> b)
        {
            b.ToTable("PurchaseOrder", Schema);
            b.Property(x => x.Number).HasMaxLength(30).IsRequired();
            b.Property(x => x.DeliveryAddress).HasMaxLength(300);
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.ApprovedBy).HasMaxLength(256);
            b.Property(x => x.RejectionReason).HasMaxLength(300);
            b.Property(x => x.CancelReason).HasMaxLength(300);
            b.Property(x => x.CloseReason).HasMaxLength(300);
            b.Property(x => x.UpfrontBillNo).HasMaxLength(50);
            b.Property(x => x.UpfrontBilledBy).HasMaxLength(256);
            b.Property(x => x.AdvanceAmount).HasPrecision(18, 2);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.Total);
            b.Ignore(x => x.IsOpenForReceiving);
            b.Ignore(x => x.IsBilledUpfront);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => x.Status);
            b.HasIndex(x => x.SupplierId);
            b.HasIndex(x => x.ProjectId);
            b.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => x.QuotationId);
            b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        }

        public void Configure(EntityTypeBuilder<PurchaseOrderLine> b)
        {
            b.ToTable("PurchaseOrderLine", Schema);
            b.Property(x => x.Quantity).HasPrecision(18, 4);
            b.Property(x => x.UnitPrice).HasPrecision(18, 4);
            b.Property(x => x.ReceivedQuantity).HasPrecision(18, 4);
            b.Ignore(x => x.OpenQuantity);
            b.Ignore(x => x.Total);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => x.RequisitionLineId);
        }
    }
}
