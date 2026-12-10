using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> builder)
    {
        builder.ToTable("purchase_order_lines", table =>
        {
            table.HasCheckConstraint("ck_purchase_order_lines_ordered_qty", "ordered_qty > 0");
            table.HasCheckConstraint("ck_purchase_order_lines_unit_rate_minor_units", "unit_rate_minor_units >= 0");
            table.HasCheckConstraint("ck_purchase_order_lines_line_amount_minor_units", "line_amount_minor_units >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.PurchaseOrderId).HasColumnName("purchase_order_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ExternalPurchaseOrder>().WithMany().HasForeignKey(row => row.PurchaseOrderId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MaterialRequestId).HasColumnName("material_request_id").HasMaxLength(64);
        builder.HasOne<MaterialRequest>().WithMany().HasForeignKey(row => row.MaterialRequestId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ItemCode).HasColumnName("item_code").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ItemDescription).HasColumnName("item_description").HasMaxLength(255).IsRequired();
        builder.Property(row => row.Unit).HasColumnName("unit").HasMaxLength(32).IsRequired();
        builder.Property(row => row.OrderedQty).HasColumnName("ordered_qty").HasColumnType("numeric(14,3)").HasPrecision(14, 3);
        builder.Property(row => row.UnitRateMinorUnits).HasColumnName("unit_rate_minor_units").HasColumnType("numeric(18,4)").HasPrecision(18, 4);
        builder.Property(row => row.LineAmountMinorUnits).HasColumnName("line_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.PurchaseOrderId, row.ItemCode })
            .IsUnique()
            .HasFilter("item_code IS NOT NULL");
    }
}
