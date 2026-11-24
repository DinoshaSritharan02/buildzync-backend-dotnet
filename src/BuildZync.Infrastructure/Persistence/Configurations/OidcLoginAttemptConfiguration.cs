using BuildZync.Domain.Modules.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class OidcLoginAttemptConfiguration : IEntityTypeConfiguration<OidcLoginAttemptEntity>
{
    public void Configure(EntityTypeBuilder<OidcLoginAttemptEntity> builder)
    {
        builder.ToTable("oidc_login_attempts", table =>
        {
            table.HasCheckConstraint(
                "ck_oidc_login_attempts_platform",
                "client_platform IN ('FlutterOwner', 'AngularContractor')");

            table.HasCheckConstraint(
                "ck_oidc_login_attempts_category",
                "requested_category IN ('OWNER', 'CONTRACTOR_PM')");

            table.HasCheckConstraint(
                "ck_oidc_login_attempts_consumed_state",
                "(consumed_at IS NULL AND proof_fingerprint IS NULL AND verified_issuer IS NULL AND verified_subject IS NULL) OR (consumed_at IS NOT NULL AND proof_fingerprint IS NOT NULL AND verified_issuer IS NOT NULL AND verified_subject IS NOT NULL AND consumed_at <= expires_at)");

            table.HasCheckConstraint(
                "ck_oidc_login_attempts_ticket_state",
                "(onboarding_ticket_hash IS NULL AND ticket_expires_at IS NULL AND ticket_redeemed_at IS NULL) OR (consumed_at IS NOT NULL AND onboarding_ticket_hash IS NOT NULL AND ticket_expires_at IS NOT NULL AND ticket_expires_at >= consumed_at AND (ticket_redeemed_at IS NULL OR (ticket_redeemed_at >= consumed_at AND ticket_redeemed_at <= ticket_expires_at)))");
        });

        builder.HasKey(attempt => attempt.Id);

        builder.Property(attempt => attempt.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(attempt => attempt.StateHash)
            .HasColumnName("state_hash")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();

        builder.Property(attempt => attempt.NonceHash)
            .HasColumnName("nonce_hash")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();

        builder.Property(attempt => attempt.Audience)
            .HasColumnName("audience")
            .HasMaxLength(255)
            .IsRequired();

        builder.Property(attempt => attempt.ClientPlatform)
            .HasColumnName("client_platform")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(attempt => attempt.RequestedCategory)
            .HasColumnName("requested_category")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(attempt => attempt.CodeChallenge)
            .HasColumnName("code_challenge")
            .HasMaxLength(128);

        builder.Property(attempt => attempt.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(attempt => attempt.ConsumedAt)
            .HasColumnName("consumed_at")
            .HasColumnType("timestamptz");

        builder.Property(attempt => attempt.ProofFingerprint)
            .HasColumnName("proof_fingerprint")
            .HasMaxLength(64)
            .IsFixedLength();

        builder.Property(attempt => attempt.VerifiedIssuer)
            .HasColumnName("verified_issuer")
            .HasMaxLength(255);

        builder.Property(attempt => attempt.VerifiedSubject)
            .HasColumnName("verified_subject")
            .HasMaxLength(255);

        builder.Property(attempt => attempt.VerifiedEmail)
            .HasColumnName("verified_email")
            .HasMaxLength(255);

        builder.Property(attempt => attempt.EmailVerifiedAtProof)
            .HasColumnName("email_verified_at_proof")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(attempt => attempt.OnboardingTicketHash)
            .HasColumnName("onboarding_ticket_hash")
            .HasMaxLength(64)
            .IsFixedLength();

        builder.Property(attempt => attempt.TicketExpiresAt)
            .HasColumnName("ticket_expires_at")
            .HasColumnType("timestamptz");

        builder.Property(attempt => attempt.TicketRedeemedAt)
            .HasColumnName("ticket_redeemed_at")
            .HasColumnType("timestamptz");

        builder.Property(attempt => attempt.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .HasDefaultValueSql("CURRENT_TIMESTAMP")
            .IsRequired();

        builder.HasIndex(attempt => attempt.ProofFingerprint)
            .HasDatabaseName("ix_oidc_login_attempts_proof_fingerprint")
            .IsUnique()
            .HasFilter("proof_fingerprint IS NOT NULL");

        builder.HasIndex(attempt => attempt.OnboardingTicketHash)
            .HasDatabaseName("ix_oidc_login_attempts_onboarding_ticket_hash")
            .IsUnique()
            .HasFilter("onboarding_ticket_hash IS NOT NULL");

        builder.HasIndex(attempt => attempt.ExpiresAt)
            .HasDatabaseName("ix_oidc_login_attempts_expires_at");

        builder.HasIndex(attempt => attempt.TicketExpiresAt)
            .HasDatabaseName("ix_oidc_login_attempts_ticket_expires_at")
            .HasFilter("ticket_expires_at IS NOT NULL");
    }
}
