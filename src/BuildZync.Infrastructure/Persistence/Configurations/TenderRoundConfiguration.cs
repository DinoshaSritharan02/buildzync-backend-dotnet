using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TenderRoundConfiguration : IEntityTypeConfiguration<TenderRound>
{
    public void Configure(EntityTypeBuilder<TenderRound> builder)
    {
        builder.ToTable("tender_rounds");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.OwnerUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(24).IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.SubmissionDeadlineAt).HasColumnName("submission_deadline_at").HasColumnType("timestamptz");
        builder.Property(row => row.TargetBudgetDisclosed).HasColumnName("target_budget_disclosed").HasDefaultValue(false);
        builder.Property(row => row.ScopeVersion).HasColumnName("scope_version").HasDefaultValue(1);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
