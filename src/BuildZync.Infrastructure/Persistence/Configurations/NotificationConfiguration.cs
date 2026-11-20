using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.RecipientUserId).HasColumnName("recipient_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RecipientUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(180).IsRequired();
        builder.Property(row => row.Body).HasColumnName("body").HasColumnType("text").IsRequired();
        builder.Property(row => row.DeepLinkRoute).HasColumnName("deep_link_route").HasMaxLength(200);
        builder.Property(row => row.IsRead).HasColumnName("is_read").HasDefaultValue(false);
        builder.Property(row => row.ReadAt).HasColumnName("read_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64);
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SourceEntityType).HasColumnName("source_entity_type").HasMaxLength(48);
        builder.Property(row => row.SourceEntityId).HasColumnName("source_entity_id").HasMaxLength(64);
        builder.HasIndex(row => new { row.RecipientUserId, row.IsRead, row.CreatedAt }).IsDescending(false, false, true);
    }
}
