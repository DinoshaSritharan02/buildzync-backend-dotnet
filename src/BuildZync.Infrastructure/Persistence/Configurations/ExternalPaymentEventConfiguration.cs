using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ExternalPaymentEventConfiguration : IEntityTypeConfiguration<ExternalPaymentEvent>
{
    public void Configure(EntityTypeBuilder<ExternalPaymentEvent> builder)
    {
        builder.ToTable("external_payment_events", table =>
        {
            table.HasCheckConstraint("ck_external_payment_events_amount_minor_units", "amount_minor_units > 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ClaimId).HasColumnName("claim_id").HasMaxLength(64);
        builder.HasOne<MilestoneClaim>().WithMany().HasForeignKey(row => row.ClaimId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PaymentRecordId).HasColumnName("payment_record_id").HasMaxLength(64);
        builder.HasOne<ExternalPaymentRecord>().WithMany().HasForeignKey(row => row.PaymentRecordId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ActorRole).HasColumnName("actor_role").HasMaxLength(32).IsRequired();
        builder.Property(row => row.EventType).HasColumnName("event_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.AmountMinorUnits).HasColumnName("amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
    }
}
