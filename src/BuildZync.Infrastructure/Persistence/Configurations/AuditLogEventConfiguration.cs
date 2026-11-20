using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AuditLogEventConfiguration : IEntityTypeConfiguration<AuditLogEvent>
{
    public void Configure(EntityTypeBuilder<AuditLogEvent> builder)
    {
        builder.ToTable("audit_log_events");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.EntityType).HasColumnName("entity_type").HasMaxLength(40).IsRequired();
        builder.Property(row => row.EntityId).HasColumnName("entity_id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ActionType).HasColumnName("action_type").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ActorRole).HasColumnName("actor_role").HasMaxLength(32).IsRequired();
        builder.Property(row => row.IpAddress).HasColumnName("ip_address").HasMaxLength(45);
        builder.Property(row => row.UserAgent).HasColumnName("user_agent").HasColumnType("text");
        builder.Property(row => row.Summary).HasColumnName("summary").HasColumnType("text").IsRequired();
        builder.Property(row => row.Rationale).HasColumnName("rationale").HasColumnType("text");
        builder.Property(row => row.BeforeSnapshotJson).HasColumnName("before_snapshot_json").HasColumnType("jsonb");
        builder.Property(row => row.AfterSnapshotJson).HasColumnName("after_snapshot_json").HasColumnType("jsonb");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
        builder.Property(row => row.ActorOrgId).HasColumnName("actor_org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.ActorOrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64);
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RequestId).HasColumnName("request_id").HasMaxLength(100);
        builder.HasIndex(row => row.OccurredAt).IsDescending(true);
        builder.HasIndex(row => new { row.EntityType, row.EntityId });
    }
}
