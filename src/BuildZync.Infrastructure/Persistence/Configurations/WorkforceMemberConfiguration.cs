using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class WorkforceMemberConfiguration : IEntityTypeConfiguration<WorkforceMember>
{
    public void Configure(EntityTypeBuilder<WorkforceMember> builder)
    {
        builder.ToTable("workforce_members");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AssignedProjectId).HasColumnName("assigned_project_id").HasMaxLength(64);
        builder.Property(row => row.FullName).HasColumnName("full_name").HasMaxLength(150).IsRequired();
        builder.Property(row => row.TradeType).HasColumnName("trade_type").HasMaxLength(64).IsRequired();
        builder.Property(row => row.SkillLevel).HasColumnName("skill_level").HasMaxLength(24).IsRequired();
        builder.Property(row => row.DailyWageMinorUnits).HasColumnName("daily_wage_minor_units").HasColumnType("bigint");
        builder.Property(row => row.NicOrRegNumber).HasColumnName("nic_or_reg_number").HasMaxLength(32);
        builder.Property(row => row.Phone).HasColumnName("phone").HasMaxLength(32);
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("Active").IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
