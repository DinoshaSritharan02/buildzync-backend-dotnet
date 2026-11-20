using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class OwnerSavedContractorConfiguration : IEntityTypeConfiguration<OwnerSavedContractor>
{
    public void Configure(EntityTypeBuilder<OwnerSavedContractor> builder)
    {
        builder.ToTable("owner_saved_contractors");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.OwnerUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SavedAt).HasColumnName("saved_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.OwnerUserId, row.OrgId }).IsUnique();
    }
}
