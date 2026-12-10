using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class UnforeseenWorkEventConfiguration : IEntityTypeConfiguration<UnforeseenWorkEvent>
{
    public void Configure(EntityTypeBuilder<UnforeseenWorkEvent> builder)
    {
        builder.ToTable("unforeseen_work_events");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReportedByUserId).HasColumnName("reported_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ReportedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(row => row.ImpactEstimateMinorUnits).HasColumnName("impact_estimate_minor_units").HasColumnType("bigint");
        builder.Property(row => row.OwnerAckStatus).HasColumnName("owner_ack_status").HasMaxLength(24).HasDefaultValue("Pending").IsRequired();
        builder.Property(row => row.LinkedVariationId).HasColumnName("linked_variation_id").HasMaxLength(64);
        builder.HasOne<VariationRequest>().WithMany().HasForeignKey(row => row.LinkedVariationId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
