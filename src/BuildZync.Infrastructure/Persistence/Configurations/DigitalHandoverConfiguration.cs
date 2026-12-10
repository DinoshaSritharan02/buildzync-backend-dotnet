using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class DigitalHandoverConfiguration : IEntityTypeConfiguration<DigitalHandover>
{
    public void Configure(EntityTypeBuilder<DigitalHandover> builder)
    {
        builder.ToTable("digital_handovers");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.CompletionCertificateUrl).HasColumnName("completion_certificate_url").HasColumnType("text");
        builder.Property(row => row.KeysHandedOverDate).HasColumnName("keys_handed_over_date").HasColumnType("date");
        builder.Property(row => row.WarrantyDocsPackUrl).HasColumnName("warranty_docs_pack_url").HasColumnType("text");
        builder.Property(row => row.FinalPaymentCleared).HasColumnName("final_payment_cleared").HasDefaultValue(false);
        builder.Property(row => row.ReturnReason).HasColumnName("return_reason").HasColumnType("text");
        builder.Property(row => row.HandedOverByPmUserId).HasColumnName("handed_over_by_pm_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.HandedOverByPmUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AcceptedByOwnerAt).HasColumnName("accepted_by_owner_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.SubmittedAt).HasColumnName("submitted_at").HasColumnType("timestamptz");
        builder.Property(row => row.AcknowledgedByOwnerUserId).HasColumnName("acknowledged_by_owner_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AcknowledgedByOwnerUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CompletionFileAssetId).HasColumnName("completion_file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.CompletionFileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.WarrantyFileAssetId).HasColumnName("warranty_file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.WarrantyFileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PackageVersion).HasColumnName("package_version").HasDefaultValue(1).IsRequired();
        builder.Property(row => row.IsFinalLocked).HasColumnName("is_final_locked").HasDefaultValue(false).IsRequired();
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(row => row.ChecklistJson).HasColumnName("checklist_json").HasColumnType("jsonb").HasDefaultValue("[]").IsRequired();
        builder.Property(row => row.PrivateDocumentsJson).HasColumnName("private_documents_json").HasColumnType("jsonb").HasDefaultValue("[]").IsRequired();
        builder.HasIndex(row => row.ProjectId).IsUnique();
    }
}
