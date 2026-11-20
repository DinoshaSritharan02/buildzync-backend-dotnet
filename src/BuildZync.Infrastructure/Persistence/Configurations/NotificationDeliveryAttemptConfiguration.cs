using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class NotificationDeliveryAttemptConfiguration : IEntityTypeConfiguration<NotificationDeliveryAttempt>
{
    public void Configure(EntityTypeBuilder<NotificationDeliveryAttempt> builder)
    {
        builder.ToTable("notification_delivery_attempts");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.NotificationId).HasColumnName("notification_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Notification>().WithMany().HasForeignKey(row => row.NotificationId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Channel).HasColumnName("channel").HasMaxLength(20).IsRequired();
        builder.Property(row => row.AttemptNo).HasColumnName("attempt_no");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.ProviderMessageId).HasColumnName("provider_message_id").HasMaxLength(120);
        builder.Property(row => row.LastErrorCode).HasColumnName("last_error_code").HasMaxLength(100);
        builder.Property(row => row.AttemptedAt).HasColumnName("attempted_at").HasColumnType("timestamptz");
        builder.Property(row => row.NextRetryAt).HasColumnName("next_retry_at").HasColumnType("timestamptz");
    }
}
