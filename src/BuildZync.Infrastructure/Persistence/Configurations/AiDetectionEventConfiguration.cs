using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Workforce;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiDetectionEventConfiguration : IEntityTypeConfiguration<AiDetectionEvent>
{
    public void Configure(EntityTypeBuilder<AiDetectionEvent> builder)
    {
        builder.ToTable("ai_detection_events", table =>
        {
            table.HasCheckConstraint("ck_ai_detection_events_confidence", "confidence IS NULL OR (confidence >= 0 AND confidence <= 1)");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.JobId).HasColumnName("job_id").HasMaxLength(64).IsRequired();
        builder.HasOne<AiJobRun>().WithMany().HasForeignKey(row => row.JobId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OutputId).HasColumnName("output_id").HasMaxLength(64);
        builder.HasOne<AiGeneratedOutput>().WithMany().HasForeignKey(row => row.OutputId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SourceChatMessageId).HasColumnName("source_chat_message_id").HasMaxLength(64);
        builder.HasOne<ProjectChatMessage>().WithMany().HasForeignKey(row => row.SourceChatMessageId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SourceDailyReportId).HasColumnName("source_daily_report_id").HasMaxLength(64);
        builder.HasOne<DailySiteReport>().WithMany().HasForeignKey(row => row.SourceDailyReportId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SourceTaskId).HasColumnName("source_task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.SourceTaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DetectedChangeSummary).HasColumnName("detected_change_summary").HasColumnType("text").IsRequired();
        builder.Property(row => row.ImpactHintJson).HasColumnName("impact_hint_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.Confidence).HasColumnName("confidence").HasColumnType("numeric(5,4)").HasPrecision(5, 4);
        builder.Property(row => row.ReviewState).HasColumnName("review_state").HasMaxLength(32).HasDefaultValue("NeedsPMReview").IsRequired();
        builder.Property(row => row.ReviewedByUserId).HasColumnName("reviewed_by_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ReviewedByUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReviewedAt).HasColumnName("reviewed_at").HasColumnType("timestamptz");
        builder.Property(row => row.ReviewReason).HasColumnName("review_reason").HasColumnType("text");
        builder.Property(row => row.LinkedVariationId).HasColumnName("linked_variation_id").HasMaxLength(64);
        builder.HasOne<VariationRequest>().WithMany().HasForeignKey(row => row.LinkedVariationId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => new { row.ProjectId, row.ReviewState, row.CreatedAt }).IsDescending(false, false, true);
    }
}
