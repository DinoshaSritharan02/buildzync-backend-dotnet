using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.ToTable("projects", table =>
        {
            table.HasCheckConstraint(
                "ck_projects_baseline_budget_minor_units",
                "baseline_budget_minor_units IS NULL OR baseline_budget_minor_units >= 0");
        });

        builder.HasKey(project => project.Id);

        builder.Property(project => project.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(project => project.OwnerUserId)
            .HasColumnName("owner_user_id")
            .HasMaxLength(64);

        builder.Property(project => project.AwardedContractorOrgId)
            .HasColumnName("awarded_contractor_org_id")
            .HasMaxLength(64);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(project => project.OwnerUserId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(project => project.AwardedContractorOrgId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(project => project.Title)
            .HasColumnName("title")
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(project => project.ProjectCode)
            .HasColumnName("project_code")
            .HasMaxLength(32)
            .IsRequired();

        builder.HasIndex(project => project.ProjectCode)
            .IsUnique();

        builder.Property(project => project.ProjectType)
            .HasColumnName("project_type")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(project => project.Location)
            .HasColumnName("location")
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(project => project.District)
            .HasColumnName("district")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(project => project.StartDate)
            .HasColumnName("start_date")
            .HasColumnType("date");

        builder.Property(project => project.ExpectedCompletionDate)
            .HasColumnName("expected_completion_date")
            .HasColumnType("date");

        builder.Property(project => project.RequestedHandoverMonths)
            .HasColumnName("requested_handover_months")
            .HasDefaultValue(12)
            .IsRequired();

        builder.Property(project => project.CurrentPhase)
            .HasColumnName("current_phase")
            .HasMaxLength(64)
            .HasDefaultValue("Draft")
            .IsRequired();

        builder.Property(project => project.BaselineBudgetMinorUnits)
            .HasColumnName("baseline_budget_minor_units")
            .HasColumnType("bigint");

        builder.Property(project => project.ApprovedContractMinorUnits)
            .HasColumnName("approved_contract_minor_units")
            .HasColumnType("bigint")
            .HasDefaultValue(0L)
            .IsRequired();

        builder.Property(project => project.TotalPaidMinorUnits)
            .HasColumnName("total_paid_minor_units")
            .HasColumnType("bigint")
            .HasDefaultValue(0L)
            .IsRequired();

        builder.Property(project => project.Status)
            .HasColumnName("status")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(project => project.DraftReadinessPct)
            .HasColumnName("draft_readiness_pct")
            .HasDefaultValue(0)
            .IsRequired();

        // Legacy dictionary flag. origin_type is the documented source of truth.
        builder.Property(project => project.IsPrivateTender)
            .HasColumnName("is_private_tender")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(project => project.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(project => project.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(project => project.OriginType)
            .HasColumnName("origin_type")
            .HasMaxLength(32)
            .HasDefaultValue("OwnerCreated")
            .IsRequired();

        builder.Property(project => project.PrivateOwnerLinkStatus)
            .HasColumnName("private_owner_link_status")
            .HasMaxLength(24);

        builder.Property(project => project.OwnerRequiredStartDate)
            .HasColumnName("owner_required_start_date")
            .HasColumnType("date");

        builder.Property(project => project.RowVersion)
            .HasColumnName("row_version")
            .HasColumnType("bigint")
            .HasDefaultValue(1L)
            .IsRequired()
            .IsConcurrencyToken();
    }
}
