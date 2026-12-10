using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class NotificationTemplateConfiguration : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> builder)
    {
        builder.ToTable("notification_templates");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TemplateKey).HasColumnName("template_key").HasMaxLength(100).IsRequired();
        builder.Property(row => row.Channel).HasColumnName("channel").HasMaxLength(20).IsRequired();
        builder.Property(row => row.Locale).HasColumnName("locale").HasMaxLength(8).IsRequired();
        builder.Property(row => row.VersionNo).HasColumnName("version_no").HasDefaultValue(1);
        builder.Property(row => row.SubjectTemplate).HasColumnName("subject_template").HasColumnType("text");
        builder.Property(row => row.BodyTemplate).HasColumnName("body_template").HasColumnType("text").IsRequired();
        builder.Property(row => row.IsPublished).HasColumnName("is_published").HasDefaultValue(false);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.TemplateKey, row.Channel, row.Locale, row.VersionNo }).IsUnique();
    }
}
