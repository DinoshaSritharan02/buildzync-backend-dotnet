using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class VerificationRequestConfiguration : IEntityTypeConfiguration<VerificationRequest>
{
    public void Configure(EntityTypeBuilder<VerificationRequest> builder)
    {
        builder.ToTable("verification_requests");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SubmittedByUserId).HasColumnName("submitted_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SubmittedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CidaCertificateFileUrl).HasColumnName("cida_certificate_file_url").HasColumnType("text").IsRequired();
        builder.Property(row => row.BrnDocumentUrl).HasColumnName("brn_document_url").HasColumnType("text").IsRequired();
        builder.Property(row => row.TaxClearanceUrl).HasColumnName("tax_clearance_url").HasColumnType("text");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.AssignedAdminUserId).HasColumnName("assigned_admin_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AssignedAdminUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ChecklistState).HasColumnName("checklist_state").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.RejectionRationale).HasColumnName("rejection_rationale").HasColumnType("text");
        builder.Property(row => row.ReviewedAt).HasColumnName("reviewed_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
