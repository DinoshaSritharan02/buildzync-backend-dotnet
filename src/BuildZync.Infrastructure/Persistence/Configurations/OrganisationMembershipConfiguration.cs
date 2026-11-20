using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class OrganisationMembershipConfiguration : IEntityTypeConfiguration<OrganisationMembership>
{
    public void Configure(EntityTypeBuilder<OrganisationMembership> builder)
    {
        builder.ToTable("organisation_memberships");

        builder.HasKey(membership => membership.Id);

        builder.Property(membership => membership.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(membership => membership.OrgId)
            .HasColumnName("org_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(membership => membership.OrgId)
            .IsRequired()
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(membership => membership.UserId)
            .HasColumnName("user_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(membership => membership.UserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(membership => new { membership.OrgId, membership.UserId })
            .IsUnique();

        builder.Property(membership => membership.MembershipRole)
            .HasColumnName("membership_role")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(membership => membership.Status)
            .HasColumnName("status")
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(membership => membership.JoinedAt)
            .HasColumnName("joined_at")
            .HasColumnType("timestamptz");

        builder.Property(membership => membership.RevokedAt)
            .HasColumnName("revoked_at")
            .HasColumnType("timestamptz");

        builder.Property(membership => membership.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();
    }
}
