using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ClaimLineItemConfiguration : IEntityTypeConfiguration<ClaimLineItem>
{
    public void Configure(EntityTypeBuilder<ClaimLineItem> builder)
    {
        builder.ToTable("claim_line_items");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ClaimId).HasColumnName("claim_id").HasMaxLength(64).IsRequired();
        builder.HasOne<MilestoneClaim>().WithMany().HasForeignKey(row => row.ClaimId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SourceType).HasColumnName("source_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.SourceId).HasColumnName("source_id").HasMaxLength(64);
        builder.Property(row => row.Description).HasColumnName("description").HasMaxLength(255).IsRequired();
        builder.Property(row => row.AmountMinorUnits).HasColumnName("amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(32).IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
