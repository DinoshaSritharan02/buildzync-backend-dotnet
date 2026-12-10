using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class CompanyAiKnowledgeDocConfiguration : IEntityTypeConfiguration<CompanyAiKnowledgeDoc>
{
    public void Configure(EntityTypeBuilder<CompanyAiKnowledgeDoc> builder)
    {
        builder.ToTable("company_ai_knowledge_docs");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.VaultId).HasColumnName("vault_id").HasMaxLength(64).IsRequired();
        builder.HasOne<CompanyAiVault>().WithMany().HasForeignKey(row => row.VaultId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DocumentTitle).HasColumnName("document_title").HasMaxLength(200).IsRequired();
        builder.Property(row => row.FileUrl).HasColumnName("file_url").HasColumnType("text");
        builder.Property(row => row.FileSizeBytes).HasColumnName("file_size_bytes").HasColumnType("bigint");
        builder.Property(row => row.MimeType).HasColumnName("mime_type").HasMaxLength(100).IsRequired();
        builder.Property(row => row.DocType).HasColumnName("doc_type").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.ErrorMessage).HasColumnName("error_message").HasColumnType("text");
        builder.Property(row => row.ChunkCount).HasColumnName("chunk_count").HasDefaultValue(0);
        builder.Property(row => row.UploadedByUserId).HasColumnName("uploaded_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UploadedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.FileAssetId).HasColumnName("file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.FileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
    }
}
