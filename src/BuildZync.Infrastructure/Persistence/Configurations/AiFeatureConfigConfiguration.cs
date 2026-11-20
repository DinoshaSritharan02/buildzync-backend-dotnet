using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiFeatureConfigConfiguration : IEntityTypeConfiguration<AiFeatureConfig>
{
    public void Configure(EntityTypeBuilder<AiFeatureConfig> builder)
    {
        builder.ToTable("ai_feature_configs", table =>
        {
            table.HasCheckConstraint("ck_ai_feature_configs_token_budget_monthly", "token_budget_monthly IS NULL OR token_budget_monthly >= 0");
            table.HasCheckConstraint("ck_ai_feature_configs_retention_days", "retention_days IS NULL OR retention_days >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.FeatureCode).HasColumnName("feature_code").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Enabled).HasColumnName("enabled").HasDefaultValue(false);
        builder.Property(row => row.ProviderModelId).HasColumnName("provider_model_id").HasMaxLength(100);
        builder.Property(row => row.PromptTemplateVersion).HasColumnName("prompt_template_version").HasMaxLength(64);
        builder.Property(row => row.EmbeddingModelId).HasColumnName("embedding_model_id").HasMaxLength(100);
        builder.Property(row => row.RequestsPerHour).HasColumnName("requests_per_hour").HasDefaultValue(60);
        builder.Property(row => row.TokenBudgetMonthly).HasColumnName("token_budget_monthly").HasColumnType("bigint");
        builder.Property(row => row.ReviewRequired).HasColumnName("review_required").HasDefaultValue(true);
        builder.Property(row => row.RetentionDays).HasColumnName("retention_days");
        builder.Property(row => row.AccessPolicyJson).HasColumnName("access_policy_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.ConfigVersion).HasColumnName("config_version").HasDefaultValue(1);
        builder.Property(row => row.UpdatedByUserId).HasColumnName("updated_by_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UpdatedByUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.OrgId, row.FeatureCode }).IsUnique();
        builder.HasIndex(row => row.FeatureCode).IsUnique();
        builder.HasIndex(row => new { row.FeatureCode }).IsUnique().HasFilter("org_id IS NULL");
    }
}
