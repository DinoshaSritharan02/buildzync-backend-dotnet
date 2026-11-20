using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class PrivateOwnerInviteConfiguration : IEntityTypeConfiguration<PrivateOwnerInvite>
{
    public void Configure(EntityTypeBuilder<PrivateOwnerInvite> builder)
    {
        builder.ToTable("private_owner_invites");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OwnerEmail).HasColumnName("owner_email").HasMaxLength(180).IsRequired();
        builder.Property(row => row.OwnerPhone).HasColumnName("owner_phone").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamptz");
        builder.Property(row => row.ClaimedByUserId).HasColumnName("claimed_by_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ClaimedByUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ClaimedAt).HasColumnName("claimed_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.InviteTokenHash).HasColumnName("invite_token_hash").HasMaxLength(128).IsRequired();
        builder.Property(row => row.DeclinedAt).HasColumnName("declined_at").HasColumnType("timestamptz");
        builder.Property(row => row.AcceptedIpHash).HasColumnName("accepted_ip_hash").HasMaxLength(128);
        builder.HasIndex(row => row.InviteTokenHash).IsUnique();
    }
}
