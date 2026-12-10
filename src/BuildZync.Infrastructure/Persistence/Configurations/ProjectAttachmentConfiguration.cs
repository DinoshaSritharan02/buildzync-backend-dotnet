using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectAttachmentConfiguration : IEntityTypeConfiguration<ProjectAttachment>
{
    public void Configure(EntityTypeBuilder<ProjectAttachment> builder)
    {
        builder.ToTable("project_attachments");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UploaderUserId).HasColumnName("uploader_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UploaderUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.FileName).HasColumnName("file_name").HasMaxLength(255).IsRequired();
        builder.Property(row => row.FileUrl).HasColumnName("file_url").HasColumnType("text");
        builder.Property(row => row.FileSizeBytes).HasColumnName("file_size_bytes").HasColumnType("bigint");
        builder.Property(row => row.MimeType).HasColumnName("mime_type").HasMaxLength(100).IsRequired();
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(64).IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.FileAssetId).HasColumnName("file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.FileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
    }
}
