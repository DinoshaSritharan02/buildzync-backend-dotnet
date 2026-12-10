using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class StaffInvitationConfiguration : IEntityTypeConfiguration<StaffInvitation>
{
    public void Configure(EntityTypeBuilder<StaffInvitation> builder)
    {
        builder.ToTable("staff_invitations");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.InvitedByUserId).HasColumnName("invited_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.InvitedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Email).HasColumnName("email").HasMaxLength(180).IsRequired();
        builder.Property(row => row.Phone).HasColumnName("phone").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Role).HasColumnName("role").HasMaxLength(32).IsRequired();
        builder.Property(row => row.FullName).HasColumnName("full_name").HasMaxLength(150).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamptz");
        builder.Property(row => row.AcceptedAt).HasColumnName("accepted_at").HasColumnType("timestamptz");
        builder.Property(row => row.AcceptedUserId).HasColumnName("accepted_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AcceptedUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.InviteTokenHash).HasColumnName("invite_token_hash").HasMaxLength(128).IsRequired();
        builder.Property(row => row.RevokedAt).HasColumnName("revoked_at").HasColumnType("timestamptz");
        builder.Property(row => row.AvatarUrl).HasColumnName("avatar_url").HasMaxLength(1024);
        builder.Property(row => row.AssignedProjectIdsJson).HasColumnName("assigned_project_ids").HasColumnType("text").HasDefaultValue("[]").IsRequired();
        builder.HasIndex(row => row.InviteTokenHash).IsUnique();
    }
}
