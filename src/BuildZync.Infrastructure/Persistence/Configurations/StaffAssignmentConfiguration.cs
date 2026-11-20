using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class StaffAssignmentConfiguration : IEntityTypeConfiguration<StaffAssignment>
{
    public void Configure(EntityTypeBuilder<StaffAssignment> builder)
    {
        builder.ToTable("staff_assignments");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.UserId).HasColumnName("user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.UserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AssignedRole).HasColumnName("assigned_role").HasMaxLength(32).IsRequired();
        builder.Property(row => row.AssignedByUserId).HasColumnName("assigned_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AssignedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        builder.Property(row => row.AssignedAt).HasColumnName("assigned_at").HasColumnType("timestamptz");
        builder.Property(row => row.RevokedAt).HasColumnName("revoked_at").HasColumnType("timestamptz");
        builder.Property(row => row.PermissionProfile).HasColumnName("permission_profile").HasColumnType("jsonb").HasDefaultValue("{}").IsRequired();
    }
}
