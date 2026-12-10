using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AccountRestrictionRecordConfiguration : IEntityTypeConfiguration<AccountRestrictionRecord>
{
    public void Configure(EntityTypeBuilder<AccountRestrictionRecord> builder)
    {
        builder.ToTable("account_restriction_records");

        builder.HasKey(record => record.Id);

        builder.Property(record => record.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(record => record.UserId)
            .HasColumnName("user_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(record => record.UserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(record => record.Action)
            .HasColumnName("action")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(record => record.PreviousState)
            .HasColumnName("previous_state")
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(record => record.NewState)
            .HasColumnName("new_state")
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(record => record.Rationale)
            .HasColumnName("rationale")
            .HasColumnType("text")
            .IsRequired();

        builder.Property(record => record.AdminUserId)
            .HasColumnName("admin_user_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(record => record.AdminUserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(record => record.EffectiveFrom)
            .HasColumnName("effective_from")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(record => record.EffectiveUntil)
            .HasColumnName("effective_until")
            .HasColumnType("timestamptz");

        builder.Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();
    }
}
