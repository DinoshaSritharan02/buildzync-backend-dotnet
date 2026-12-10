using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");

        builder.HasKey(user => user.Id);

        builder.Property(user => user.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(user => user.FullName)
            .HasColumnName("full_name")
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(user => user.Email)
            .HasColumnName("email")
            .HasMaxLength(180)
            .IsRequired();

        builder.HasIndex(user => user.Email)
            .IsUnique();

        builder.Property(user => user.Phone)
            .HasColumnName("phone")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(user => user.PasswordHash)
            .HasColumnName("password_hash")
            .HasMaxLength(255);

        builder.Property(user => user.MustChangePassword)
            .HasColumnName("must_change_password")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(user => user.AccountCategory)
            .HasColumnName("account_category")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(user => user.AccountState)
            .HasColumnName("account_state")
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(user => user.OrganisationId)
            .HasColumnName("organisation_id")
            .HasMaxLength(64);

        builder.HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(user => user.OrganisationId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(user => user.Address)
            .HasColumnName("address");

        builder.Property(user => user.NicNumber)
            .HasColumnName("nic_number")
            .HasMaxLength(32);

        builder.Property(user => user.CidaOwnerId)
            .HasColumnName("cida_owner_id")
            .HasMaxLength(64);

        builder.Property(user => user.AvatarUrl)
            .HasColumnName("avatar_url");

        builder.Property(user => user.PreferredLocale)
            .HasColumnName("preferred_locale")
            .HasMaxLength(8)
            .HasDefaultValue("en")
            .IsRequired();

        builder.Property(user => user.TitleLabel)
            .HasColumnName("title_label")
            .HasMaxLength(100);

        builder.Property(user => user.MfaEnabled)
            .HasColumnName("mfa_enabled")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(user => user.TokenVersion)
            .HasColumnName("token_version")
            .HasDefaultValue(1)
            .IsRequired();

        builder.Property(user => user.FailedLoginAttempts)
            .HasColumnName("failed_login_attempts")
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(user => user.RegisteredAt)
            .HasColumnName("registered_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(user => user.LastLoginAt)
            .HasColumnName("last_login_at")
            .HasColumnType("timestamptz");
    }
}
