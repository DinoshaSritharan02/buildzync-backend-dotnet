using BuildZync.Domain.Modules.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AuthChallengeConfiguration : IEntityTypeConfiguration<AuthChallenge>
{
    public void Configure(EntityTypeBuilder<AuthChallenge> builder)
    {
        builder.ToTable("auth_challenges");

        builder.HasKey(challenge => challenge.Id);

        builder.Property(challenge => challenge.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(challenge => challenge.UserId)
            .HasColumnName("user_id")
            .HasMaxLength(64);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(challenge => challenge.UserId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(challenge => challenge.Purpose)
            .HasColumnName("purpose")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(challenge => challenge.SecretHash)
            .HasColumnName("secret_hash")
            .HasMaxLength(255)
            .IsRequired();

        builder.Property(challenge => challenge.AttemptCount)
            .HasColumnName("attempt_count")
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(challenge => challenge.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(challenge => challenge.ConsumedAt)
            .HasColumnName("consumed_at")
            .HasColumnType("timestamptz");

        builder.Property(challenge => challenge.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();
    }
}
