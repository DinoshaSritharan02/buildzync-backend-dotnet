using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class HandoverEventConfiguration : IEntityTypeConfiguration<HandoverEvent>
{
    public void Configure(EntityTypeBuilder<HandoverEvent> builder)
    {
        builder.ToTable("handover_events");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.HandoverId).HasColumnName("handover_id").HasMaxLength(64).IsRequired();
        builder.HasOne<DigitalHandover>().WithMany().HasForeignKey(row => row.HandoverId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.EventType).HasColumnName("event_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ActorUserId).HasColumnName("actor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ActorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(row => row.EvidenceFileId).HasColumnName("evidence_file_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.EvidenceFileId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
    }
}
