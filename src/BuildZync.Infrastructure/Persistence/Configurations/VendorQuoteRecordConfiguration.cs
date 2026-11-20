using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class VendorQuoteRecordConfiguration : IEntityTypeConfiguration<VendorQuoteRecord>
{
    public void Configure(EntityTypeBuilder<VendorQuoteRecord> builder)
    {
        builder.ToTable("vendor_quote_records", table =>
        {
            table.HasCheckConstraint("ck_vendor_quote_records_quoted_total_minor_units", "quoted_total_minor_units IS NULL OR quoted_total_minor_units >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VendorId).HasColumnName("vendor_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ExternalVendor>().WithMany().HasForeignKey(row => row.VendorId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MaterialRequestId).HasColumnName("material_request_id").HasMaxLength(64);
        builder.HasOne<MaterialRequest>().WithMany().HasForeignKey(row => row.MaterialRequestId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.QuotedTotalMinorUnits).HasColumnName("quoted_total_minor_units").HasColumnType("bigint");
        builder.Property(row => row.FileAssetId).HasColumnName("file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.FileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RecordedByPmUserId).HasColumnName("recorded_by_pm_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RecordedByPmUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
