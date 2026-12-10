using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class CompanyAiVaultConfiguration : IEntityTypeConfiguration<CompanyAiVault>
{
    public void Configure(EntityTypeBuilder<CompanyAiVault> builder)
    {
        builder.ToTable("company_ai_vaults");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VaultName).HasColumnName("vault_name").HasMaxLength(150).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("Active").IsRequired();
        builder.Property(row => row.EmbeddingModel).HasColumnName("embedding_model").HasMaxLength(64).HasDefaultValue("text-embedding-004").IsRequired();
        builder.Property(row => row.ChunkingStrategy).HasColumnName("chunking_strategy").HasMaxLength(64).HasDefaultValue("SemanticMarkdown_512").IsRequired();
        builder.Property(row => row.TokenBudgetMonthly).HasColumnName("token_budget_monthly").HasDefaultValue(1000000);
        builder.Property(row => row.TokensConsumedCurrentMonth).HasColumnName("tokens_consumed_current_month").HasDefaultValue(0);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.HasIndex(row => row.OrgId).IsUnique();
    }
}
