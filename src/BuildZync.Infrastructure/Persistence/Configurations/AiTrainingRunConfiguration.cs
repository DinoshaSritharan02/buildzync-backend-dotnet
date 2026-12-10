using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiTrainingRunConfiguration : IEntityTypeConfiguration<AiTrainingRun>
{
    public void Configure(EntityTypeBuilder<AiTrainingRun> builder)
    {
        builder.ToTable("ai_training_runs");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.DatasetSnapshotId).HasColumnName("dataset_snapshot_id").HasMaxLength(64).IsRequired();
        builder.HasOne<AiDatasetSnapshot>().WithMany().HasForeignKey(row => row.DatasetSnapshotId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.FeatureCode).HasColumnName("feature_code").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TrainingFramework).HasColumnName("training_framework").HasMaxLength(40).HasDefaultValue("ML.NET").IsRequired();
        builder.Property(row => row.AlgorithmName).HasColumnName("algorithm_name").HasMaxLength(120).IsRequired();
        builder.Property(row => row.HyperparametersJson).HasColumnName("hyperparameters_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.StartedByUserId).HasColumnName("started_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.StartedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.StartedAt).HasColumnName("started_at").HasColumnType("timestamptz");
        builder.Property(row => row.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamptz");
        builder.Property(row => row.MetricsJson).HasColumnName("metrics_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.EvaluationProtocolVersion).HasColumnName("evaluation_protocol_version").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ArtifactFileId).HasColumnName("artifact_file_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.ArtifactFileId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ErrorCode).HasColumnName("error_code").HasMaxLength(80);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
