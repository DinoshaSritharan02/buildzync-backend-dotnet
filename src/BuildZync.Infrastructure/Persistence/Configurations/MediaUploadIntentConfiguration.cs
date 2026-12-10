using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MediaUploadIntentConfiguration : IEntityTypeConfiguration<MediaUploadIntent>
{
    public void Configure(EntityTypeBuilder<MediaUploadIntent> builder)
    {
        builder.ToTable("media_upload_intents", table =>
        {
            table.HasCheckConstraint(
                "ck_media_upload_intents_intended_size_bytes",
                "intended_size_bytes > 0 AND intended_size_bytes <= 15728640");
            table.HasCheckConstraint(
                "ck_media_upload_intents_attempt_count",
                "attempt_count >= 1");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UploadedByUserId).HasColumnName("uploaded_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UploadedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.IntendedMimeType).HasColumnName("intended_mime_type").HasMaxLength(120).IsRequired();
        builder.Property(row => row.IntendedSizeBytes).HasColumnName("intended_size_bytes").HasColumnType("bigint");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.AttemptCount).HasColumnName("attempt_count").HasDefaultValue(1);
        builder.Property(row => row.CompletedFileAssetId).HasColumnName("completed_file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.CompletedFileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
