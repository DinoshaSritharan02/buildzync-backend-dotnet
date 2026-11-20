using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectDocumentConfiguration : IEntityTypeConfiguration<ProjectDocument>
{
    public void Configure(EntityTypeBuilder<ProjectDocument> builder)
    {
        builder.ToTable("project_documents");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(row => row.DocCode).HasColumnName("doc_code").HasMaxLength(64).IsRequired();
        builder.Property(row => row.CurrentRevision).HasColumnName("current_revision").HasMaxLength(16).HasDefaultValue("Rev-01").IsRequired();
        builder.Property(row => row.FileUrl).HasColumnName("file_url").HasColumnType("text");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("Current").IsRequired();
        builder.Property(row => row.UploadedByUserId).HasColumnName("uploaded_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UploadedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RequiresOwnerAcknowledgement).HasColumnName("requires_owner_acknowledgement").HasDefaultValue(false);
        builder.Property(row => row.AcknowledgedByOwnerAt).HasColumnName("acknowledged_by_owner_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(row => row.OwnerPublicationStatus).HasColumnName("owner_publication_status").HasMaxLength(24).HasDefaultValue("Internal").IsRequired();
        builder.HasIndex(row => new { row.ProjectId, row.DocCode }).IsUnique();
    }
}
