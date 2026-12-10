using BuildZync.Domain.Modules.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class UserExternalIdentityConfiguration : IEntityTypeConfiguration<UserExternalIdentity>
{
    public void Configure(EntityTypeBuilder<UserExternalIdentity> builder)
    {
        builder.ToTable("user_external_identities", table =>
        {
            table.HasCheckConstraint(
                "ck_user_external_identities_provider_code",
                "provider_code = 'google'");
        });

        builder.HasKey(identity => identity.Id);

        builder.Property(identity => identity.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(identity => identity.UserId)
            .HasColumnName("user_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(identity => identity.UserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(identity => identity.ProviderCode)
            .HasColumnName("provider_code")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(identity => identity.Issuer)
            .HasColumnName("issuer")
            .HasMaxLength(255)
            .IsRequired();

        builder.Property(identity => identity.Subject)
            .HasColumnName("subject")
            .HasMaxLength(255)
            .IsRequired();

        builder.HasIndex(identity => new { identity.Issuer, identity.Subject })
            .IsUnique();

        builder.Property(identity => identity.EmailAtLink)
            .HasColumnName("email_at_link")
            .HasMaxLength(180);

        builder.Property(identity => identity.EmailVerifiedAtLink)
            .HasColumnName("email_verified_at_link")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(identity => identity.LinkMethod)
            .HasColumnName("link_method")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(identity => identity.LinkedByUserId)
            .HasColumnName("linked_by_user_id")
            .HasMaxLength(64);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(identity => identity.LinkedByUserId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(identity => identity.LinkedAt)
            .HasColumnName("linked_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(identity => identity.LastAuthenticatedAt)
            .HasColumnName("last_authenticated_at")
            .HasColumnType("timestamptz");

        builder.Property(identity => identity.LinkStatus)
            .HasColumnName("link_status")
            .HasMaxLength(20)
            .HasDefaultValue("Active")
            .IsRequired();

        builder.HasIndex(identity => new { identity.UserId, identity.ProviderCode })
            .IsUnique()
            .HasFilter("\"link_status\" = 'Active'");

        builder.Property(identity => identity.RevokedAt)
            .HasColumnName("revoked_at")
            .HasColumnType("timestamptz");

        builder.Property(identity => identity.RevokedByUserId)
            .HasColumnName("revoked_by_user_id")
            .HasMaxLength(64);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(identity => identity.RevokedByUserId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(identity => identity.RowVersion)
            .HasColumnName("row_version")
            .HasColumnType("bigint")
            .HasDefaultValue(1L)
            .IsRequired()
            .IsConcurrencyToken();
    }
}
