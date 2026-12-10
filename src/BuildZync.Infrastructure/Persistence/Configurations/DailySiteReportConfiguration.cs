using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class DailySiteReportConfiguration : IEntityTypeConfiguration<DailySiteReport>
{
    public void Configure(EntityTypeBuilder<DailySiteReport> builder)
    {
        builder.ToTable("daily_site_reports", table =>
        {
            table.HasCheckConstraint("ck_daily_site_reports_labour_headcount", "labour_headcount >= 0");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReportDate).HasColumnName("report_date").HasColumnType("date");
        builder.Property(row => row.WeatherCondition).HasColumnName("weather_condition").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TemperatureC).HasColumnName("temperature_c").HasColumnType("numeric(4,1)").HasPrecision(4, 1);
        builder.Property(row => row.SiteSupervisorUserId).HasColumnName("site_supervisor_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SiteSupervisorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SummaryOfWork).HasColumnName("summary_of_work").HasColumnType("text").IsRequired();
        builder.Property(row => row.LabourHeadcount).HasColumnName("labour_headcount");
        builder.Property(row => row.MachineryOnSite).HasColumnName("machinery_on_site").HasColumnType("text");
        builder.Property(row => row.DeliveriesReceived).HasColumnName("deliveries_received").HasColumnType("text");
        builder.Property(row => row.DelaysOrStoppages).HasColumnName("delays_or_stoppages").HasColumnType("text");
        builder.Property(row => row.SafetyIncidents).HasColumnName("safety_incidents").HasColumnType("text").HasDefaultValue("None").IsRequired();
        builder.Property(row => row.Photos).HasColumnName("photos").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).HasDefaultValue("Submitted").IsRequired();
        builder.Property(row => row.PmApprovedAt).HasColumnName("pm_approved_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.VersionNo).HasColumnName("version_no").HasDefaultValue(1);
        builder.Property(row => row.ReviewedByPmUserId).HasColumnName("reviewed_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ReviewedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReviewedAt).HasColumnName("reviewed_at").HasColumnType("timestamptz");
        builder.Property(row => row.PublishedAt).HasColumnName("published_at").HasColumnType("timestamptz");
        builder.Property(row => row.PublishedByPmUserId).HasColumnName("published_by_pm_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.PublishedByPmUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReturnReason).HasColumnName("return_reason").HasColumnType("text");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => new { row.ProjectId, row.ReportDate, row.SiteSupervisorUserId, row.VersionNo }).IsUnique();
    }
}
