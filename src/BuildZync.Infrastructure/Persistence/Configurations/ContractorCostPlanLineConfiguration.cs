using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ContractorCostPlanLineConfiguration : IEntityTypeConfiguration<ContractorCostPlanLine>
{
    public void Configure(EntityTypeBuilder<ContractorCostPlanLine> builder)
    {
        builder.ToTable("contractor_cost_plan_lines");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Subcategory).HasColumnName("subcategory").HasMaxLength(100).IsRequired();
        builder.Property(row => row.PlannedCostMinorUnits).HasColumnName("planned_cost_minor_units").HasColumnType("bigint");
        builder.Property(row => row.CommittedCostMinorUnits).HasColumnName("committed_cost_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.ActualCostMinorUnits).HasColumnName("actual_cost_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.VarianceMinorUnits).HasColumnName("variance_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
    }
}
