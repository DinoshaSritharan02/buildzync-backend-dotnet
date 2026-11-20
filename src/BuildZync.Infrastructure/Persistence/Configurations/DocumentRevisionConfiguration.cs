using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class DocumentRevisionConfiguration : IEntityTypeConfiguration<DocumentRevision>
{
    public void Configure(EntityTypeBuilder<DocumentRevision> builder)
    {
        builder.ToTable("document_revisions");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.DocumentId).HasColumnName("document_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectDocument>().WithMany().HasForeignKey(row => row.DocumentId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RevisionCode).HasColumnName("revision_code").HasMaxLength(32).IsRequired();
        builder.Property(row => row.FileAssetId).HasColumnName("file_asset_id").HasMaxLength(64).IsRequired();
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.FileAssetId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UploadedByUserId).HasColumnName("uploaded_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UploadedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReviewState).HasColumnName("review_state").HasMaxLength(24).IsRequired();
        builder.Property(row => row.PublicationState).HasColumnName("publication_state").HasMaxLength(24).HasDefaultValue("Internal").IsRequired();
        builder.Property(row => row.PublishedByPmUserId).HasColumnName("published_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.PublishedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PublishedAt).HasColumnName("published_at").HasColumnType("timestamptz");
        builder.Property(row => row.AcknowledgedByOwnerAt).HasColumnName("acknowledged_by_owner_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.DocumentId, row.RevisionCode }).IsUnique();
    }
}
