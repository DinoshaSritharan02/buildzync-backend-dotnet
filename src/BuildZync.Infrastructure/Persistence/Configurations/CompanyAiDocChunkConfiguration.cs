using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Organisations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pgvector;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class CompanyAiDocChunkConfiguration : IEntityTypeConfiguration<CompanyAiDocChunk>
{
    public void Configure(EntityTypeBuilder<CompanyAiDocChunk> builder)
    {
        builder.ToTable("company_ai_doc_chunks");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.DocId).HasColumnName("doc_id").HasMaxLength(64).IsRequired();
        builder.HasOne<CompanyAiKnowledgeDoc>()
            .WithMany()
            .HasForeignKey(row => row.DocId)
            .IsRequired(true)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Property(row => row.VaultId).HasColumnName("vault_id").HasMaxLength(64).IsRequired();
        builder.HasOne<CompanyAiVault>()
            .WithMany()
            .HasForeignKey(row => row.VaultId)
            .IsRequired(true)
            .OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(row => row.OrgId)
            .IsRequired(true)
            .OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ChunkIndex).HasColumnName("chunk_index").IsRequired();
        builder.Property(row => row.ChunkText).HasColumnName("chunk_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.TokenCount).HasColumnName("token_count").IsRequired();

        builder.Property(row => row.MetadataJson)
            .HasColumnName("metadata")
            .HasColumnType("jsonb")
            .HasDefaultValue("{}")
            .IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.EmbeddingModel).HasColumnName("embedding_model").HasMaxLength(100).IsRequired();

        builder.HasIndex(row => new { row.OrgId, row.DocId });
    }

    internal static void ConfigureVectorColumn(EntityTypeBuilder<CompanyAiDocChunk> builder, bool isNpgsqlProvider)
    {
        var vectorComparer = new ValueComparer<float[]>(
            (left, right) => left != null && right != null ? Enumerable.SequenceEqual(left, right) : ReferenceEquals(left, right),
            value => value == null ? 0 : value.Aggregate(value.Length, (hash, item) => HashCode.Combine(hash, item)),
            value => value == null ? Array.Empty<float>() : value.ToArray());

        var prop = builder.Property(row => row.Embedding)
            .HasColumnName("embedding")
            .IsRequired();

        if (isNpgsqlProvider)
        {
            prop.HasColumnType("vector(1536)")
                .HasConversion(
                    value => new Vector(value),
                    vector => vector.ToArray());

            builder.HasIndex(row => row.Embedding)
                .HasMethod("hnsw")
                .HasOperators("vector_cosine_ops");
        }

        prop.Metadata.SetValueComparer(vectorComparer);
    }
}
