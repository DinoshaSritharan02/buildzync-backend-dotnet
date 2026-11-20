using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AttendanceMusterVerificationConfiguration : IEntityTypeConfiguration<AttendanceMusterVerification>
{
    public void Configure(EntityTypeBuilder<AttendanceMusterVerification> builder)
    {
        builder.ToTable("attendance_muster_verifications");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Date).HasColumnName("date").HasColumnType("date");
        builder.Property(row => row.ShiftType).HasColumnName("shift_type").HasMaxLength(24).HasDefaultValue("Day").IsRequired();
        builder.Property(row => row.SupervisorUserId).HasColumnName("supervisor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SupervisorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MusterPhotoUrl).HasColumnName("muster_photo_url").HasColumnType("text");
        builder.Property(row => row.WorkerCountPresent).HasColumnName("worker_count_present");
        builder.Property(row => row.GeoLatitude).HasColumnName("geo_latitude").HasColumnType("numeric(10,7)").HasPrecision(10, 7);
        builder.Property(row => row.GeoLongitude).HasColumnName("geo_longitude").HasColumnType("numeric(10,7)").HasPrecision(10, 7);
        builder.Property(row => row.VerifiedByPmUserId).HasColumnName("verified_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.VerifiedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VerificationStatus).HasColumnName("verification_status").HasMaxLength(24).HasDefaultValue("Pending").IsRequired();
        builder.Property(row => row.PhotoPurgedAfterVerification).HasColumnName("photo_purged_after_verification").HasDefaultValue(false);
        builder.Property(row => row.VerifiedAt).HasColumnName("verified_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.StorageDeleteStatus).HasColumnName("storage_delete_status").HasMaxLength(20).HasDefaultValue("NotRequested").IsRequired();
        builder.Property(row => row.StorageDeletedAt).HasColumnName("storage_deleted_at").HasColumnType("timestamptz");
        builder.Property(row => row.MusterFileAssetId).HasColumnName("muster_file_asset_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.MusterFileAssetId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
    }
}
