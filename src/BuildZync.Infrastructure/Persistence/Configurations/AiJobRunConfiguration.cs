using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiJobRunConfiguration : IEntityTypeConfiguration<AiJobRun>
{
    public void Configure(EntityTypeBuilder<AiJobRun> builder)
    {
        builder.ToTable("ai_job_runs");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64);
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RequestedByUserId).HasColumnName("requested_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RequestedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.JobKind).HasColumnName("job_kind").HasMaxLength(40).IsRequired();
        builder.Property(row => row.ConfigId).HasColumnName("config_id").HasMaxLength(64);
        builder.HasOne<AiFeatureConfig>().WithMany().HasForeignKey(row => row.ConfigId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PromptVersion).HasColumnName("prompt_version").HasMaxLength(64);
        builder.Property(row => row.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamptz");
        builder.Property(row => row.ModelId).HasColumnName("model_id").HasMaxLength(100).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.SourceEntityType).HasColumnName("source_entity_type").HasMaxLength(48);
        builder.Property(row => row.SourceEntityId).HasColumnName("source_entity_id").HasMaxLength(64);
        builder.Property(row => row.OutputFileId).HasColumnName("output_file_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.OutputFileId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UsageJson).HasColumnName("usage_json").HasColumnType("jsonb").HasDefaultValue("{}").IsRequired();
        builder.Property(row => row.ErrorCode).HasColumnName("error_code").HasMaxLength(100);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
