using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class DailyReportReviewEventConfiguration : IEntityTypeConfiguration<DailyReportReviewEvent>
{
    public void Configure(EntityTypeBuilder<DailyReportReviewEvent> builder)
    {
        builder.ToTable("daily_report_review_events");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ReportId).HasColumnName("report_id").HasMaxLength(64).IsRequired();
        builder.HasOne<DailySiteReport>().WithMany().HasForeignKey(row => row.ReportId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.EventType).HasColumnName("event_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.FromStatus).HasColumnName("from_status").HasMaxLength(32);
        builder.Property(row => row.ToStatus).HasColumnName("to_status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
    }
}
