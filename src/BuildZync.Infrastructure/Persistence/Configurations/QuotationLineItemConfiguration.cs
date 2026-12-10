using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class QuotationLineItemConfiguration : IEntityTypeConfiguration<QuotationLineItem>
{
    public void Configure(EntityTypeBuilder<QuotationLineItem> builder)
    {
        builder.ToTable("quotation_line_items", table =>
        {
            table.HasCheckConstraint("ck_quotation_line_items_amount_minor_units", "amount_minor_units IS NULL OR amount_minor_units >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.QuotationId).HasColumnName("quotation_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Quotation>().WithMany().HasForeignKey(row => row.QuotationId).IsRequired(true).OnDelete(DeleteBehavior.Cascade);
        builder.Property(row => row.ItemCode).HasColumnName("item_code").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Description).HasColumnName("description").HasMaxLength(255).IsRequired();
        builder.Property(row => row.Unit).HasColumnName("unit").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Quantity).HasColumnName("quantity").HasColumnType("numeric(12,2)").HasPrecision(12, 2);
        builder.Property(row => row.RateMinorUnits).HasColumnName("rate_minor_units").HasColumnType("bigint");
        builder.Property(row => row.AmountMinorUnits).HasColumnName("amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.IsOptional).HasColumnName("is_optional").HasDefaultValue(false);
        builder.Property(row => row.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
    }
}
