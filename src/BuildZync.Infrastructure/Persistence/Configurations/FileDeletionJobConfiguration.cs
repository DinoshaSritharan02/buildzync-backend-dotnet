using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class FileDeletionJobConfiguration : IEntityTypeConfiguration<FileDeletionJob>
{
    public void Configure(EntityTypeBuilder<FileDeletionJob> builder)
    {
        builder.ToTable("file_deletion_jobs");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.FileAssetId).HasColumnName("file_asset_id").HasMaxLength(64).IsRequired();
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.FileAssetId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(40).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.AttemptCount).HasColumnName("attempt_count").HasDefaultValue(0);
        builder.Property(row => row.LastErrorCode).HasColumnName("last_error_code").HasMaxLength(100);
        builder.Property(row => row.QueuedAt).HasColumnName("queued_at").HasColumnType("timestamptz");
        builder.Property(row => row.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.Status, row.QueuedAt });
    }
}
