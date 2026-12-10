using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MaterialReceiptConfiguration : IEntityTypeConfiguration<MaterialReceipt>
{
    public void Configure(EntityTypeBuilder<MaterialReceipt> builder)
    {
        builder.ToTable("material_receipts");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.PoId).HasColumnName("po_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ExternalPurchaseOrder>().WithMany().HasForeignKey(row => row.PoId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.GateKeeperUserId).HasColumnName("gate_keeper_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.GateKeeperUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.GrnNumber).HasColumnName("grn_number").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ReceivedDate).HasColumnName("received_date").HasColumnType("date");
        builder.Property(row => row.DeliveryNoteNo).HasColumnName("delivery_note_no").HasMaxLength(80).IsRequired();
        builder.Property(row => row.VehicleNo).HasColumnName("vehicle_no").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ItemsReceived).HasColumnName("items_received").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.ConditionStatus).HasColumnName("condition_status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.DeliverySlipPhotoUrl).HasColumnName("delivery_slip_photo_url").HasColumnType("text").IsRequired();
        builder.Property(row => row.DiscrepanciesNote).HasColumnName("discrepancies_note").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.ReviewStatus).HasColumnName("review_status").HasMaxLength(24).HasDefaultValue("Submitted").IsRequired();
        builder.Property(row => row.PublishedToOwner).HasColumnName("published_to_owner").HasDefaultValue(false);
        builder.Property(row => row.ReviewedByPmUserId).HasColumnName("reviewed_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ReviewedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(row => row.GrnNumber).IsUnique();
    }
}
