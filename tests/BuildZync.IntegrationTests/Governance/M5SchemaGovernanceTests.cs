using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Reads the compiled EF model only. It does not open a connection or invent an M5 migration.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M5SchemaGovernanceTests
{
    [Fact]
    public void Current_field_event_model_is_mapped_and_still_missing_same_project_constraints()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=9;Database=m5_schema_model_only;Username=model;Password=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var tables = model.GetEntityTypes()
            .Select(entity => entity.GetTableName())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("daily_site_reports", tables);
        Assert.Contains("daily_report_review_events", tables);
        Assert.Contains("attendance_records", tables);
        Assert.Contains("task_evidence", tables);
        Assert.Contains("task_defect_events", tables);
        Assert.Contains("quality_inspections", tables);
        Assert.Contains("file_assets", tables);
        Assert.Contains("media_upload_intents", tables);
        Assert.Contains("file_deletion_jobs", tables);
        Assert.Contains("company_ai_vaults", tables);
        Assert.Contains("ai_job_runs", tables);
        Assert.Contains("ai_generated_outputs", tables);
        Assert.Contains("ai_voice_transcripts", tables);
        Assert.Null(model.FindEntityType(typeof(BuildZync.Domain.Modules.FieldOperations.DailySiteReport)));
        Assert.Null(model.FindEntityType(typeof(BuildZync.Domain.Modules.FieldOperations.Media.FileAsset)));
        Assert.Null(model.FindEntityType(typeof(BuildZync.Domain.Modules.FieldOperations.Media.TaskEvidence)));

        var evidence = model.FindEntityType(typeof(TaskEvidence))!;
        Assert.Equal(64, evidence.FindProperty("Id")!.GetMaxLength());
        Assert.All(evidence.GetForeignKeys(), foreignKey => Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior));
        Assert.Contains(
            evidence.GetForeignKeys(),
            foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(ProjectTask)
                && foreignKey.Properties.Select(p => p.Name).SequenceEqual(["ProjectId", "TaskId"]));
        Assert.Empty(evidence.GetCheckConstraints());
        Assert.DoesNotContain(evidence.GetIndexes(), index => index.IsUnique);

        var defects = model.FindEntityType(typeof(TaskDefectEvent))!;
        Assert.DoesNotContain(defects.GetForeignKeys(), foreignKey => foreignKey.Properties.Count > 1);
        Assert.Empty(defects.GetCheckConstraints());

        var inspection = model.FindEntityType(typeof(QualityInspection))!;
        Assert.DoesNotContain(inspection.GetForeignKeys(), foreignKey => foreignKey.Properties.Count > 1);

        var report = model.FindEntityType(typeof(DailySiteReport))!;
        Assert.Contains(
            report.GetIndexes(),
            index => index.IsUnique
                && index.Properties.Select(property => property.Name)
                    .SequenceEqual(["ProjectId", "ReportDate", "SiteSupervisorUserId", "VersionNo"]));
        Assert.Contains(report.GetCheckConstraints(), check => check.Name == "ck_daily_site_reports_labour_headcount");

        var attendance = model.FindEntityType(typeof(AttendanceRecord))!;
        Assert.Contains(attendance.GetIndexes(), index => index.IsUnique);
        Assert.Null(attendance.FindProperty("DailyWageMinorUnits"));

        var file = model.FindEntityType(typeof(FileAsset))!;
        Assert.Contains(file.GetCheckConstraints(), check => check.Name == "ck_file_assets_size_bytes");
        Assert.Contains(file.GetCheckConstraints(), check => check.Name == "ck_file_assets_object_key_safe");
        Assert.Contains(file.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == "ObjectKey"));
        Assert.Contains(file.GetIndexes(), index => index.IsUnique && index.Properties.Select(property => property.Name).SequenceEqual(["ProjectId", "Id"]));
        Assert.True(file.FindProperty("ProjectId")!.IsNullable);
        Assert.True(file.FindProperty("OrgId")!.IsNullable);

        var uploadIntent = model.FindEntityType(typeof(MediaUploadIntent))!;
        Assert.Equal("media_upload_intents", uploadIntent.GetTableName());
        Assert.Contains(uploadIntent.GetCheckConstraints(), check => check.Name == "ck_media_upload_intents_intended_size_bytes");
        Assert.Contains(uploadIntent.GetCheckConstraints(), check => check.Name == "ck_media_upload_intents_attempt_count");

        var vault = model.FindEntityType(typeof(CompanyAiVault))!;
        Assert.Contains(vault.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == "OrgId"));

        var job = model.FindEntityType(typeof(AiJobRun))!;
        Assert.True(job.FindProperty("OrgId")!.IsNullable);
        Assert.True(job.FindProperty("ProjectId")!.IsNullable);

        var output = model.FindEntityType(typeof(AiGeneratedOutput))!;
        Assert.NotNull(output.FindProperty("ReviewRequired"));
        Assert.True(output.FindProperty("OrgId")!.IsNullable);
        Assert.NotNull(output.FindProperty("OutputJson"));

        var transcript = model.FindEntityType(typeof(AiVoiceTranscript))!;
        Assert.NotNull(transcript.FindProperty("RawTranscript"));
        Assert.NotNull(transcript.FindProperty("StructuredReportDraftJson"));
        Assert.NotNull(transcript.FindProperty("AudioRetentionUntil"));
    }
}
