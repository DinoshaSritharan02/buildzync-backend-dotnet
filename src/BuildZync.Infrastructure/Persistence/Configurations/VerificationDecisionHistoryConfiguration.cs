using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class VerificationDecisionHistoryConfiguration : IEntityTypeConfiguration<VerificationDecisionHistory>
{
    public void Configure(EntityTypeBuilder<VerificationDecisionHistory> builder)
    {
        builder.ToTable("verification_decision_history");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.VerificationRequestId).HasColumnName("verification_request_id").HasMaxLength(64).IsRequired();
        builder.HasOne<VerificationRequest>().WithMany().HasForeignKey(row => row.VerificationRequestId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ActorAdminUserId).HasColumnName("actor_admin_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorAdminUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PriorState).HasColumnName("prior_state").HasMaxLength(32);
        builder.Property(row => row.ResultState).HasColumnName("result_state").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(row => row.DecidedAt).HasColumnName("decided_at").HasColumnType("timestamptz");
    }
}
