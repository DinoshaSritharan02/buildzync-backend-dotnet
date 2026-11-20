using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiPredictionSnapshotConfiguration : IEntityTypeConfiguration<AiPredictionSnapshot>
{
    public void Configure(EntityTypeBuilder<AiPredictionSnapshot> builder)
    {
        builder.ToTable("ai_prediction_snapshots", table =>
        {
            table.HasCheckConstraint("ck_ai_prediction_snapshots_horizon_days", "horizon_days > 0");
            table.HasCheckConstraint("ck_ai_prediction_snapshots_risk_probability", "risk_probability IS NULL OR (risk_probability >= 0 AND risk_probability <= 1)");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.JobId).HasColumnName("job_id").HasMaxLength(64).IsRequired();
        builder.HasOne<AiJobRun>().WithMany().HasForeignKey(row => row.JobId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OutputId).HasColumnName("output_id").HasMaxLength(64);
        builder.HasOne<AiGeneratedOutput>().WithMany().HasForeignKey(row => row.OutputId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PredictionType).HasColumnName("prediction_type").HasMaxLength(32).IsRequired();
        builder.Property(row => row.AsOfDate).HasColumnName("as_of_date").HasColumnType("date");
        builder.Property(row => row.HorizonDays).HasColumnName("horizon_days");
        builder.Property(row => row.BaselineContractMinorUnits).HasColumnName("baseline_contract_minor_units").HasColumnType("bigint");
        builder.Property(row => row.ForecastTotalCostMinorUnits).HasColumnName("forecast_total_cost_minor_units").HasColumnType("bigint");
        builder.Property(row => row.ForecastOverrunMinorUnits).HasColumnName("forecast_overrun_minor_units").HasColumnType("bigint");
        builder.Property(row => row.BaselineCompletionDate).HasColumnName("baseline_completion_date").HasColumnType("date");
        builder.Property(row => row.ForecastCompletionDate).HasColumnName("forecast_completion_date").HasColumnType("date");
        builder.Property(row => row.ForecastDelayDays).HasColumnName("forecast_delay_days");
        builder.Property(row => row.RiskProbability).HasColumnName("risk_probability").HasColumnType("numeric(5,4)").HasPrecision(5, 4);
        builder.Property(row => row.InputSnapshotHash).HasColumnName("input_snapshot_hash").HasMaxLength(64).HasColumnType("char(64)").IsRequired();
        builder.Property(row => row.AssumptionsJson).HasColumnName("assumptions_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.RiskDriversJson).HasColumnName("risk_drivers_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.ReviewState).HasColumnName("review_state").HasMaxLength(32).HasDefaultValue("Advisory").IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.ProjectId, row.PredictionType, row.AsOfDate }).IsDescending(false, false, true);
    }
}
