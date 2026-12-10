using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Workforce;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiVoiceTranscriptConfiguration : IEntityTypeConfiguration<AiVoiceTranscript>
{
    public void Configure(EntityTypeBuilder<AiVoiceTranscript> builder)
    {
        builder.ToTable("ai_voice_transcripts");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.JobId).HasColumnName("job_id").HasMaxLength(64).IsRequired();
        builder.HasOne<AiJobRun>().WithMany().HasForeignKey(row => row.JobId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SpeakerUserId).HasColumnName("speaker_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SpeakerUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AudioFileId).HasColumnName("audio_file_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.AudioFileId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DraftDailyReportId).HasColumnName("draft_daily_report_id").HasMaxLength(64);
        builder.HasOne<DailySiteReport>().WithMany().HasForeignKey(row => row.DraftDailyReportId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.InputLocale).HasColumnName("input_locale").HasMaxLength(8);
        builder.Property(row => row.DetectedLocale).HasColumnName("detected_locale").HasMaxLength(8);
        builder.Property(row => row.RawTranscript).HasColumnName("raw_transcript").HasColumnType("text").IsRequired();
        builder.Property(row => row.CorrectedTranscript).HasColumnName("corrected_transcript").HasColumnType("text");
        builder.Property(row => row.StructuredReportDraftJson).HasColumnName("structured_report_draft_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.ReviewState).HasColumnName("review_state").HasMaxLength(32).HasDefaultValue("Draft").IsRequired();
        builder.Property(row => row.ConsentRecordedAt).HasColumnName("consent_recorded_at").HasColumnType("timestamptz");
        builder.Property(row => row.SupervisorConfirmedAt).HasColumnName("supervisor_confirmed_at").HasColumnType("timestamptz");
        builder.Property(row => row.AudioRetentionUntil).HasColumnName("audio_retention_until").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.ProjectId, row.CreatedAt }).IsDescending(false, true);
        builder.HasIndex(row => row.JobId);
    }
}
