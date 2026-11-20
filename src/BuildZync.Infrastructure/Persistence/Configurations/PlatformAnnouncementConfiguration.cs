using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class PlatformAnnouncementConfiguration : IEntityTypeConfiguration<PlatformAnnouncement>
{
    public void Configure(EntityTypeBuilder<PlatformAnnouncement> builder)
    {
        builder.ToTable("platform_announcements");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(row => row.Message).HasColumnName("message").HasColumnType("text").IsRequired();
        builder.Property(row => row.TargetRoles).HasColumnName("target_roles").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.Priority).HasColumnName("priority").HasMaxLength(16).HasDefaultValue("Standard").IsRequired();
        builder.Property(row => row.BannerColor).HasColumnName("banner_color").HasMaxLength(24).HasDefaultValue("Orange").IsRequired();
        builder.Property(row => row.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        builder.Property(row => row.ValidFrom).HasColumnName("valid_from").HasColumnType("timestamptz");
        builder.Property(row => row.ValidUntil).HasColumnName("valid_until").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedByAdminId).HasColumnName("created_by_admin_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.CreatedByAdminId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
