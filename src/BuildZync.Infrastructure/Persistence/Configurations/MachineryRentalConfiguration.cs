using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class MachineryRentalConfiguration : IEntityTypeConfiguration<MachineryRental>
{
    public void Configure(EntityTypeBuilder<MachineryRental> builder)
    {
        builder.ToTable("machinery_rentals");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.EquipmentType).HasColumnName("equipment_type").HasMaxLength(100).IsRequired();
        builder.Property(row => row.SupplierId).HasColumnName("supplier_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ExternalVendor>().WithMany().HasForeignKey(row => row.SupplierId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.StartDate).HasColumnName("start_date").HasColumnType("date");
        builder.Property(row => row.EndDate).HasColumnName("end_date").HasColumnType("date");
        builder.Property(row => row.DailyRateMinorUnits).HasColumnName("daily_rate_minor_units").HasColumnType("bigint");
        builder.Property(row => row.TotalCostMinorUnits).HasColumnName("total_cost_minor_units").HasColumnType("bigint").HasDefaultValue(0L);
        builder.Property(row => row.OperatorIncluded).HasColumnName("operator_included").HasDefaultValue(true);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("Active").IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
