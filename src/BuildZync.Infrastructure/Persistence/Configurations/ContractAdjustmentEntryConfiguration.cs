using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ContractAdjustmentEntryConfiguration : IEntityTypeConfiguration<ContractAdjustmentEntry>
{
    public void Configure(EntityTypeBuilder<ContractAdjustmentEntry> builder)
    {
        builder.ToTable("contract_adjustment_entries");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AgreementId).HasColumnName("agreement_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Agreement>().WithMany().HasForeignKey(row => row.AgreementId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SourceType).HasColumnName("source_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.SourceId).HasColumnName("source_id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.AmountMinorUnits).HasColumnName("amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.PostedByUserId).HasColumnName("posted_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.PostedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ApprovedByOwnerUserId).HasColumnName("approved_by_owner_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ApprovedByOwnerUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReversesEntryId).HasColumnName("reverses_entry_id").HasMaxLength(64);
        builder.HasOne<ContractAdjustmentEntry>().WithMany().HasForeignKey(row => row.ReversesEntryId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PostedAt).HasColumnName("posted_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.ProjectId, row.SourceType, row.SourceId }).IsUnique();
    }
}
