using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ExternalPurchaseOrderConfiguration : IEntityTypeConfiguration<ExternalPurchaseOrder>
{
    public void Configure(EntityTypeBuilder<ExternalPurchaseOrder> builder)
    {
        builder.ToTable("external_purchase_orders");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VendorId).HasColumnName("vendor_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ExternalVendor>().WithMany().HasForeignKey(row => row.VendorId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PoNumber).HasColumnName("po_number").HasMaxLength(64).IsRequired();
        builder.Property(row => row.MaterialRequestId).HasColumnName("material_request_id").HasMaxLength(64).IsRequired();
        builder.HasOne<MaterialRequest>().WithMany().HasForeignKey(row => row.MaterialRequestId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64);
        builder.Property(row => row.LinkedVariationId).HasColumnName("linked_variation_id").HasMaxLength(64);
        builder.Property(row => row.PaymentStatus).HasColumnName("payment_status").HasMaxLength(32).HasDefaultValue("PendingDisbursement").IsRequired();
        builder.Property(row => row.ExpenseId).HasColumnName("expense_id").HasMaxLength(64);
        builder.Property(row => row.PaidAt).HasColumnName("paid_at").HasColumnType("timestamptz");
        builder.Property(row => row.Items).HasColumnName("items").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.TotalAmountMinorUnits).HasColumnName("total_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.Currency).HasColumnName("currency").HasMaxLength(8).HasDefaultValue("LKR").IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ExpectedDeliveryDate).HasColumnName("expected_delivery_date").HasColumnType("date");
        builder.Property(row => row.IssuedByUserId).HasColumnName("issued_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.IssuedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.IssuedAt).HasColumnName("issued_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => row.PoNumber).IsUnique();
    }
}
