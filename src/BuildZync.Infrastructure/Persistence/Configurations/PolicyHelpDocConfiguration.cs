using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class PolicyHelpDocConfiguration : IEntityTypeConfiguration<PolicyHelpDoc>
{
    public void Configure(EntityTypeBuilder<PolicyHelpDoc> builder)
    {
        builder.ToTable("policy_help_docs");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Slug).HasColumnName("slug").HasMaxLength(80).IsRequired();
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(180).IsRequired();
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TargetPortal).HasColumnName("target_portal").HasMaxLength(32).HasDefaultValue("All").IsRequired();
        builder.Property(row => row.Locale).HasColumnName("locale").HasMaxLength(8).HasDefaultValue("en").IsRequired();
        builder.Property(row => row.MarkdownContent).HasColumnName("markdown_content").HasColumnType("text").IsRequired();
        builder.Property(row => row.Version).HasColumnName("version").HasMaxLength(16).IsRequired();
        builder.Property(row => row.IsPublished).HasColumnName("is_published").HasDefaultValue(true);
        builder.Property(row => row.LastUpdatedByAdminId).HasColumnName("last_updated_by_admin_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.LastUpdatedByAdminId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.Slug, row.Locale, row.Version }).IsUnique();
    }
}
