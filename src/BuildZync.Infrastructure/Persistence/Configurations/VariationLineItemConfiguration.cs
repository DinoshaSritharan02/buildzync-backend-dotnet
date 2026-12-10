using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class VariationLineItemConfiguration : IEntityTypeConfiguration<VariationLineItem>
{
    public void Configure(EntityTypeBuilder<VariationLineItem> builder)
    {
        builder.ToTable("variation_line_items");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.VariationId).HasColumnName("variation_id").HasMaxLength(64).IsRequired();
        builder.HasOne<VariationRequest>().WithMany().HasForeignKey(row => row.VariationId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.LineCode).HasColumnName("line_code").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ItemDescription).HasColumnName("item_description").HasColumnType("text").IsRequired();
        builder.Property(row => row.Qty).HasColumnName("qty").HasColumnType("numeric(14,3)").HasPrecision(14, 3);
        builder.Property(row => row.Unit).HasColumnName("unit").HasMaxLength(32).IsRequired();
        builder.Property(row => row.UnitRateMinorUnits).HasColumnName("unit_rate_minor_units").HasColumnType("numeric(18,4)").HasPrecision(18, 4);
        builder.Property(row => row.AmountMinorUnits).HasColumnName("amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.VariationId, row.LineCode }).IsUnique();
    }
}
