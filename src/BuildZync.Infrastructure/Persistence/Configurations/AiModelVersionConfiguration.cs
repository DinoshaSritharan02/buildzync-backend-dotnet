using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiModelVersionConfiguration : IEntityTypeConfiguration<AiModelVersion>
{
    public void Configure(EntityTypeBuilder<AiModelVersion> builder)
    {
        builder.ToTable("ai_model_versions");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TrainingRunId).HasColumnName("training_run_id").HasMaxLength(64).IsRequired();
        builder.HasOne<AiTrainingRun>().WithMany().HasForeignKey(row => row.TrainingRunId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ModelKey).HasColumnName("model_key").HasMaxLength(100).IsRequired();
        builder.Property(row => row.ModelVersion).HasColumnName("model_version").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ArtifactFileId).HasColumnName("artifact_file_id").HasMaxLength(64).IsRequired();
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.ArtifactFileId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ArtifactSha256).HasColumnName("artifact_sha256").HasMaxLength(64).HasColumnType("char(64)").IsRequired();
        builder.Property(row => row.FeatureSchemaVersion).HasColumnName("feature_schema_version").HasMaxLength(64).IsRequired();
        builder.Property(row => row.EvaluationSummaryJson).HasColumnName("evaluation_summary_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("Candidate").IsRequired();
        builder.Property(row => row.ApprovedByUserId).HasColumnName("approved_by_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ApprovedByUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ApprovedAt).HasColumnName("approved_at").HasColumnType("timestamptz");
        builder.Property(row => row.DeployedAt).HasColumnName("deployed_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.OrgId, row.ModelKey, row.ModelVersion }).IsUnique();
        builder.HasIndex(row => new { row.ModelKey, row.ModelVersion }).IsUnique().HasFilter("org_id IS NULL");
    }
}
