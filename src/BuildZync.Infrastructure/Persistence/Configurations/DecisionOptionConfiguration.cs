using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Commercial;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class DecisionOptionConfiguration : IEntityTypeConfiguration<DecisionOption>
{
    public void Configure(EntityTypeBuilder<DecisionOption> builder)
    {
        builder.ToTable("decision_options");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.DecisionItemId).HasColumnName("decision_item_id").HasMaxLength(64).IsRequired();
        builder.HasOne<OwnerDecisionItem>().WithMany().HasForeignKey(row => row.DecisionItemId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OptionName).HasColumnName("option_name").HasMaxLength(180).IsRequired();
        builder.Property(row => row.Brand).HasColumnName("brand").HasMaxLength(100).IsRequired();
        builder.Property(row => row.SupplierName).HasColumnName("supplier_name").HasMaxLength(150);
        builder.Property(row => row.UnitCostImpactMinorUnits).HasColumnName("unit_cost_impact_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.ImageUrl).HasColumnName("image_url").HasColumnType("text").IsRequired();
        builder.Property(row => row.Description).HasColumnName("description").HasColumnType("text");
        builder.Property(row => row.IsRecommended).HasColumnName("is_recommended").HasDefaultValue(false);
        builder.Property(row => row.IsSelected).HasColumnName("is_selected").HasDefaultValue(false);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
