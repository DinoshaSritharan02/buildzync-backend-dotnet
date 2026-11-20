using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiDatasetSnapshotConfiguration : IEntityTypeConfiguration<AiDatasetSnapshot>
{
    public void Configure(EntityTypeBuilder<AiDatasetSnapshot> builder)
    {
        builder.ToTable("ai_dataset_snapshots", table =>
        {
            table.HasCheckConstraint("ck_ai_dataset_snapshots_record_count", "record_count >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DatasetKind).HasColumnName("dataset_kind").HasMaxLength(40).IsRequired();
        builder.Property(row => row.SourceManifestJson).HasColumnName("source_manifest_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.FeatureSchemaVersion).HasColumnName("feature_schema_version").HasMaxLength(64).IsRequired();
        builder.Property(row => row.RecordCount).HasColumnName("record_count");
        builder.Property(row => row.LabelDefinition).HasColumnName("label_definition").HasColumnType("text").IsRequired();
        builder.Property(row => row.ConsentPolicyRef).HasColumnName("consent_policy_ref").HasMaxLength(128).IsRequired();
        builder.Property(row => row.ManifestSha256).HasColumnName("manifest_sha256").HasMaxLength(64).HasColumnType("char(64)").IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.CreatedByUserId).HasColumnName("created_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.CreatedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.RetentionUntil).HasColumnName("retention_until").HasColumnType("timestamptz");
    }
}
