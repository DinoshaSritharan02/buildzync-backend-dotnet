using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiGeneratedOutputConfiguration : IEntityTypeConfiguration<AiGeneratedOutput>
{
    public void Configure(EntityTypeBuilder<AiGeneratedOutput> builder)
    {
        builder.ToTable("ai_generated_outputs");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.JobId).HasColumnName("job_id").HasMaxLength(64).IsRequired();
        builder.HasOne<AiJobRun>().WithMany().HasForeignKey(row => row.JobId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64);
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RequestedByUserId).HasColumnName("requested_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RequestedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.FeatureCode).HasColumnName("feature_code").HasMaxLength(64).IsRequired();
        builder.Property(row => row.SourceEntityType).HasColumnName("source_entity_type").HasMaxLength(64);
        builder.Property(row => row.SourceEntityId).HasColumnName("source_entity_id").HasMaxLength(64);
        builder.Property(row => row.OutputKind).HasColumnName("output_kind").HasMaxLength(40).IsRequired();
        builder.Property(row => row.OutputJson).HasColumnName("output_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.SummaryText).HasColumnName("summary_text").HasColumnType("text");
        builder.Property(row => row.ModelId).HasColumnName("model_id").HasMaxLength(100).IsRequired();
        builder.Property(row => row.PromptVersion).HasColumnName("prompt_version").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OutputSchemaVersion).HasColumnName("output_schema_version").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ReviewState).HasColumnName("review_state").HasMaxLength(32).HasDefaultValue("PendingReview").IsRequired();
        builder.Property(row => row.ReviewRequired).HasColumnName("review_required").HasDefaultValue(true);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.ReviewedAt).HasColumnName("reviewed_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => row.JobId);
        builder.HasIndex(row => new { row.ProjectId, row.FeatureCode, row.CreatedAt }).IsDescending(false, false, true);
    }
}
