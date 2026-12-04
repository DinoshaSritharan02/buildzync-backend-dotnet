using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TenderInvitationDocumentConfiguration : IEntityTypeConfiguration<TenderInvitationDocument>
{
    public void Configure(EntityTypeBuilder<TenderInvitationDocument> builder)
    {
        builder.ToTable("tender_invitation_documents");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TenderInvitationId).HasColumnName("tender_invitation_id").HasMaxLength(64).IsRequired();
        builder.HasOne<TenderInvitation>().WithMany().HasForeignKey(row => row.TenderInvitationId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectAttachmentId).HasColumnName("project_attachment_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectAttachment>().WithMany().HasForeignKey(row => row.ProjectAttachmentId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SharedAt).HasColumnName("shared_at").HasColumnType("timestamptz");
        builder.Property(row => row.RevokedAt).HasColumnName("revoked_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedByUserId).HasColumnName("created_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.CreatedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(row => new { row.TenderInvitationId, row.ProjectAttachmentId }).IsUnique();
    }
}
