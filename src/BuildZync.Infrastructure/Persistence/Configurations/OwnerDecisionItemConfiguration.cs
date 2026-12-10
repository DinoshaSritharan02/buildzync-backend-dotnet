using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class OwnerDecisionItemConfiguration : IEntityTypeConfiguration<OwnerDecisionItem>
{
    public void Configure(EntityTypeBuilder<OwnerDecisionItem> builder)
    {
        builder.ToTable("owner_decision_items");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64);
        builder.Property(row => row.DecisionCode).HasColumnName("decision_code").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(180).IsRequired();
        builder.Property(row => row.Description).HasColumnName("description").HasColumnType("text").IsRequired();
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(64).IsRequired();
        builder.Property(row => row.DueDate).HasColumnName("due_date").HasColumnType("date");
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("Pending").IsRequired();
        builder.Property(row => row.SelectedOptionId).HasColumnName("selected_option_id").HasMaxLength(64);
        builder.HasOne<DecisionOption>().WithMany().HasForeignKey(row => row.SelectedOptionId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OwnerChoiceNote).HasColumnName("owner_choice_note").HasColumnType("text");
        builder.Property(row => row.DecisionMadeAt).HasColumnName("decision_made_at").HasColumnType("timestamptz");
        builder.Property(row => row.CostImpactMinorUnits).HasColumnName("cost_impact_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.TimeImpactDays).HasColumnName("time_impact_days").HasDefaultValue(0);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
    }
}
