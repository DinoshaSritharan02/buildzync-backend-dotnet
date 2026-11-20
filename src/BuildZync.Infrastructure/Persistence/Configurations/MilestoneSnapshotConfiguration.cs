using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MilestoneSnapshotConfiguration : IEntityTypeConfiguration<MilestoneSnapshot>
{
    public void Configure(EntityTypeBuilder<MilestoneSnapshot> builder)
    {
        builder.ToTable("milestone_snapshots");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Milestone>().WithMany().HasForeignKey(row => row.MilestoneId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SnapshotType).HasColumnName("snapshot_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.RecordedByUserId).HasColumnName("recorded_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RecordedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SnapshotData).HasColumnName("snapshot_data").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
