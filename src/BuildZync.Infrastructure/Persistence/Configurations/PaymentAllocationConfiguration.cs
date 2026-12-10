using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> builder)
    {
        builder.ToTable("payment_allocations", table =>
        {
            table.HasCheckConstraint("ck_payment_allocations_allocated_amount_minor_units", "allocated_amount_minor_units > 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.PaymentEventId).HasColumnName("payment_event_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ExternalPaymentEvent>().WithMany().HasForeignKey(row => row.PaymentEventId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ClaimId).HasColumnName("claim_id").HasMaxLength(64).IsRequired();
        builder.HasOne<MilestoneClaim>().WithMany().HasForeignKey(row => row.ClaimId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AllocatedAmountMinorUnits).HasColumnName("allocated_amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.AllocatedByUserId).HasColumnName("allocated_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AllocatedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => row.ClaimId);
        builder.HasIndex(row => row.PaymentEventId);
        builder.HasIndex(row => new { row.PaymentEventId, row.ClaimId }).IsUnique();
    }
}
