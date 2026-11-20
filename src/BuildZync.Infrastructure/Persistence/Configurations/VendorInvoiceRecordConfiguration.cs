using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class VendorInvoiceRecordConfiguration : IEntityTypeConfiguration<VendorInvoiceRecord>
{
    public void Configure(EntityTypeBuilder<VendorInvoiceRecord> builder)
    {
        builder.ToTable("vendor_invoice_records", table =>
        {
            table.HasCheckConstraint("ck_vendor_invoice_records_invoice_amount_minor_units", "invoice_amount_minor_units >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PurchaseOrderId).HasColumnName("purchase_order_id").HasMaxLength(64);
        builder.HasOne<ExternalPurchaseOrder>().WithMany().HasForeignKey(row => row.PurchaseOrderId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VendorId).HasColumnName("vendor_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ExternalVendor>().WithMany().HasForeignKey(row => row.VendorId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.InvoiceNumber).HasColumnName("invoice_number").HasMaxLength(100).IsRequired();
        builder.Property(row => row.InvoiceAmountMinorUnits).HasColumnName("invoice_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.InvoiceDate).HasColumnName("invoice_date").HasColumnType("date");
        builder.Property(row => row.FileAssetId).HasColumnName("file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.FileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.OrgId, row.VendorId, row.InvoiceNumber }).IsUnique();
    }
}
