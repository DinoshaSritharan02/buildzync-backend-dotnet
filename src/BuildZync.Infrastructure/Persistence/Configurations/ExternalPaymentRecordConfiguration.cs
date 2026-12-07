using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ExternalPaymentRecordConfiguration : IEntityTypeConfiguration<ExternalPaymentRecord>
{
    public void Configure(EntityTypeBuilder<ExternalPaymentRecord> builder)
    {
        builder.ToTable("external_payment_records", table =>
        {
            table.HasCheckConstraint("ck_external_payment_records_amount_paid_minor_units", "amount_paid_minor_units > 0");
            table.HasCheckConstraint("ck_external_payment_records_received_amount_minor_units", "received_amount_minor_units IS NULL OR received_amount_minor_units >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ClaimId).HasColumnName("claim_id").HasMaxLength(64).IsRequired();
        builder.HasOne<MilestoneClaim>().WithMany().HasForeignKey(row => row.ClaimId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PaymentRef).HasColumnName("payment_ref").HasMaxLength(100).IsRequired();
        builder.Property(row => row.PaymentMethod).HasColumnName("payment_method").HasMaxLength(32).IsRequired();
        builder.Property(row => row.BankName).HasColumnName("bank_name").HasMaxLength(100).IsRequired();
        builder.Property(row => row.AmountPaidMinorUnits).HasColumnName("amount_paid_minor_units").HasColumnType("bigint");
        builder.Property(row => row.PaymentDate).HasColumnName("payment_date").HasColumnType("date");
        builder.Property(row => row.SlipImageUrl).HasColumnName("slip_image_url").HasColumnType("text");
        builder.Property(row => row.PmVerificationStatus).HasColumnName("pm_verification_status").HasMaxLength(24).HasDefaultValue("PendingPM").IsRequired();
        builder.Property(row => row.VerifiedByPmUserId).HasColumnName("verified_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.VerifiedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VerifiedAt).HasColumnName("verified_at").HasColumnType("timestamptz");
        builder.Property(row => row.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.ReceivedAmountMinorUnits).HasColumnName("received_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.ReconciledAt).HasColumnName("reconciled_at").HasColumnType("timestamptz");
        builder.Property(row => row.SlipFileAssetId).HasColumnName("slip_file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.SlipFileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => new { row.ClaimId, row.PaymentRef }).IsUnique();
    }
}
