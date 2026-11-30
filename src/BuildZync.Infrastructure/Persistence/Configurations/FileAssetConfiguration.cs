using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class FileAssetConfiguration : IEntityTypeConfiguration<FileAsset>
{
    public void Configure(EntityTypeBuilder<FileAsset> builder)
    {
        builder.ToTable("file_assets", table =>
        {
            table.HasCheckConstraint("ck_file_assets_size_bytes", "size_bytes >= 0");
            table.HasCheckConstraint(
                "ck_file_assets_object_key_safe",
                "object_key NOT LIKE 'http%' AND object_key NOT LIKE 'intent://%'");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64);
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UploadedByUserId).HasColumnName("uploaded_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UploadedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ObjectKey).HasColumnName("object_key").HasColumnType("text").IsRequired();
        builder.Property(row => row.MimeType).HasColumnName("mime_type").HasMaxLength(100).IsRequired();
        builder.Property(row => row.SizeBytes).HasColumnName("size_bytes").HasColumnType("bigint");
        builder.Property(row => row.Sha256).HasColumnName("sha256").HasMaxLength(64).HasColumnType("char(64)").IsRequired();
        builder.Property(row => row.AccessClass).HasColumnName("access_class").HasMaxLength(32).IsRequired();
        builder.Property(row => row.StorageState).HasColumnName("storage_state").HasMaxLength(24).IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => row.ObjectKey).IsUnique();
        builder.HasIndex(row => new { row.ProjectId, row.Id }).IsUnique();
    }
}
