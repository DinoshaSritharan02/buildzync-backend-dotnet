using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MaterialReceiptLineConfiguration : IEntityTypeConfiguration<MaterialReceiptLine>
{
    public void Configure(EntityTypeBuilder<MaterialReceiptLine> builder)
    {
        builder.ToTable("material_receipt_lines", table =>
        {
            table.HasCheckConstraint("ck_material_receipt_lines_arrived_qty", "arrived_qty >= 0");
            table.HasCheckConstraint("ck_material_receipt_lines_accepted_qty", "accepted_qty >= 0");
            table.HasCheckConstraint("ck_material_receipt_lines_rejected_qty", "rejected_qty >= 0");
            table.HasCheckConstraint("ck_material_receipt_lines_damaged_qty", "damaged_qty >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ReceiptId).HasColumnName("receipt_id").HasMaxLength(64).IsRequired();
        builder.HasOne<MaterialReceipt>().WithMany().HasForeignKey(row => row.ReceiptId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PurchaseOrderLineId).HasColumnName("purchase_order_line_id").HasMaxLength(64).IsRequired();
        builder.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(row => row.PurchaseOrderLineId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ArrivedQty).HasColumnName("arrived_qty").HasColumnType("numeric(14,3)").HasPrecision(14, 3);
        builder.Property(row => row.AcceptedQty).HasColumnName("accepted_qty").HasColumnType("numeric(14,3)").HasPrecision(14, 3);
        builder.Property(row => row.RejectedQty).HasColumnName("rejected_qty").HasColumnType("numeric(14,3)").HasPrecision(14, 3);
        builder.Property(row => row.DamagedQty).HasColumnName("damaged_qty").HasColumnType("numeric(14,3)").HasPrecision(14, 3);
        builder.Property(row => row.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
