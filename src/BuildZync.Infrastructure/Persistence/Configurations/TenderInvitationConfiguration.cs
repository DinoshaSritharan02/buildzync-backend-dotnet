using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TenderInvitationConfiguration : IEntityTypeConfiguration<TenderInvitation>
{
    public void Configure(EntityTypeBuilder<TenderInvitation> builder)
    {
        builder.ToTable("tender_invitations");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.InvitedByUserId).HasColumnName("invited_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.InvitedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TenderTitle).HasColumnName("tender_title").HasMaxLength(200).IsRequired();
        builder.Property(row => row.TenderRefNo).HasColumnName("tender_ref_no").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.SubmissionDeadline).HasColumnName("submission_deadline").HasColumnType("date");
        builder.Property(row => row.SubmittedQuotationId).HasColumnName("submitted_quotation_id").HasMaxLength(64);
        builder.HasOne<Quotation>().WithMany().HasForeignKey(row => row.SubmittedQuotationId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DeclinedReason).HasColumnName("declined_reason").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(row => row.TenderRoundId).HasColumnName("tender_round_id").HasMaxLength(64).IsRequired();
        builder.HasOne<TenderRound>().WithMany().HasForeignKey(row => row.TenderRoundId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AcceptedAt).HasColumnName("accepted_at").HasColumnType("timestamptz");
        builder.Property(row => row.ResponseDueAt).HasColumnName("response_due_at").HasColumnType("timestamptz");
        builder.HasIndex(row => row.TenderRefNo).IsUnique();
        builder.HasIndex(row => new { row.TenderRoundId, row.OrgId }).IsUnique();
    }
}
