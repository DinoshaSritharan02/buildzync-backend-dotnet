using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class QuotationConfiguration : IEntityTypeConfiguration<Quotation>
{
    public void Configure(EntityTypeBuilder<Quotation> builder)
    {
        builder.ToTable("quotations");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TenderInvitationId).HasColumnName("tender_invitation_id").HasMaxLength(64).IsRequired();
        builder.HasOne<TenderInvitation>().WithMany().HasForeignKey(row => row.TenderInvitationId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SubmittedByUserId).HasColumnName("submitted_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SubmittedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.QuotationRefNo).HasColumnName("quotation_ref_no").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TotalBidMinorUnits).HasColumnName("total_bid_minor_units").HasColumnType("bigint");
        builder.Property(row => row.ProposedDurationMonths).HasColumnName("proposed_duration_months");
        builder.Property(row => row.PaymentTermsText).HasColumnName("payment_terms_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.ValidityDays).HasColumnName("validity_days").HasDefaultValue(30);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.BoqFileUrl).HasColumnName("boq_file_url").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(row => row.VersionNo).HasColumnName("version_no").HasDefaultValue(1);
        builder.Property(row => row.SupersedesQuotationId).HasColumnName("supersedes_quotation_id").HasMaxLength(64);
        builder.HasOne<Quotation>().WithMany().HasForeignKey(row => row.SupersedesQuotationId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProposedStartDate).HasColumnName("proposed_start_date").HasColumnType("date");
        builder.Property(row => row.EstimatedCompletionDate).HasColumnName("estimated_completion_date").HasColumnType("date");
        builder.Property(row => row.SubmittedAt).HasColumnName("submitted_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => new { row.TenderInvitationId, row.VersionNo }).IsUnique();
        builder.HasIndex(row => row.QuotationRefNo).IsUnique();
    }
}
