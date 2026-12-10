using BuildZync.Domain.Modules.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AuthSessionConfiguration : IEntityTypeConfiguration<AuthSession>
{
    public void Configure(EntityTypeBuilder<AuthSession> builder)
    {
        builder.ToTable("auth_sessions");

        builder.HasKey(session => session.Id);

        builder.Property(session => session.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(session => session.UserId)
            .HasColumnName("user_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(session => session.RefreshTokenHash)
            .HasColumnName("refresh_token_hash")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();

        builder.HasIndex(session => session.RefreshTokenHash)
            .IsUnique();

        builder.HasIndex(session => new { session.UserId, session.FamilyId, session.FamilyExpiresAt })
            .HasDatabaseName("ix_auth_sessions_user_family_absolute_expiry");

        builder.Property(session => session.FamilyId)
            .HasColumnName("family_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(session => session.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(session => session.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(session => session.FamilyExpiresAt)
            .HasColumnName("family_expires_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(session => session.UserTokenVersion)
            .HasColumnName("user_token_version")
            .IsRequired();

        builder.Property(session => session.MfaVerifiedAt)
            .HasColumnName("mfa_verified_at")
            .HasColumnType("timestamptz");

        builder.ToTable("auth_sessions", table => table.HasCheckConstraint(
            "ck_auth_sessions_idle_expiry_within_family", "expires_at <= family_expires_at"));

        builder.Property(session => session.LastUsedAt)
            .HasColumnName("last_used_at")
            .HasColumnType("timestamptz");

        builder.Property(session => session.RevokedAt)
            .HasColumnName("revoked_at")
            .HasColumnType("timestamptz");

        builder.Property(session => session.ClientLabel)
            .HasColumnName("client_label")
            .HasMaxLength(100);
    }
}
