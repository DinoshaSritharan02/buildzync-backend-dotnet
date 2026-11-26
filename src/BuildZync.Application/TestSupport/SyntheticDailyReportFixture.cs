using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic daily reports for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticDailyReportFixture
{
    public static readonly Guid PublishedReportId =
        Guid.Parse("c1111111-1111-4111-8111-111111111111");

    public static readonly Guid ReviewedReportId =
        Guid.Parse("c2222222-2222-4222-8222-222222222222");

    public static readonly Guid SubmittedReportId =
        Guid.Parse("c3333333-3333-4333-8333-333333333333");

    public static readonly DateOnly PublishedDate = new(2026, 11, 20);
    public static readonly DateOnly ReviewedDate = new(2026, 11, 21);
    public static readonly DateOnly SubmittedDate = new(2026, 11, 22);

    public static IReadOnlyList<DailySiteReport> SeedReports { get; } =
    [
        new(
            PublishedReportId,
            SyntheticFixtureIds.ProjectId,
            PublishedDate,
            SyntheticFixtureIds.SupervisorUserId,
            DailyReportStatus.Published,
            WeatherCondition.SunnyClear,
            "Column pour completed",
            LabourHeadcount: 12,
            VersionNo: 1,
            CreatedAt: DateTimeOffset.Parse("2026-11-20T06:00:00Z"),
            SubmittedAt: DateTimeOffset.Parse("2026-11-20T16:00:00Z"),
            RowVersion: 3,
            ReviewedByPmUserId: SyntheticFixtureIds.ContractorPmUserId,
            ReviewedAt: DateTimeOffset.Parse("2026-11-20T17:00:00Z"),
            PublishedByPmUserId: SyntheticFixtureIds.ContractorPmUserId,
            PublishedAt: DateTimeOffset.Parse("2026-11-20T18:00:00Z")),
        new(
            ReviewedReportId,
            SyntheticFixtureIds.ProjectId,
            ReviewedDate,
            SyntheticFixtureIds.SupervisorUserId,
            DailyReportStatus.Reviewed,
            WeatherCondition.PartlyCloudy,
            "Formwork inspection",
            LabourHeadcount: 8,
            VersionNo: 1,
            CreatedAt: DateTimeOffset.Parse("2026-11-21T06:00:00Z"),
            SubmittedAt: DateTimeOffset.Parse("2026-11-21T16:00:00Z"),
            RowVersion: 2,
            ReviewedByPmUserId: SyntheticFixtureIds.ContractorPmUserId,
            ReviewedAt: DateTimeOffset.Parse("2026-11-21T17:00:00Z")),
        new(
            SubmittedReportId,
            SyntheticFixtureIds.ProjectId,
            SubmittedDate,
            SyntheticFixtureIds.SupervisorUserId,
            DailyReportStatus.Submitted,
            WeatherCondition.IntermittentRain,
            "Delay due to rain — draft internals",
            LabourHeadcount: 4,
            VersionNo: 1,
            CreatedAt: DateTimeOffset.Parse("2026-11-22T06:00:00Z"),
            SubmittedAt: DateTimeOffset.Parse("2026-11-22T16:00:00Z"),
            RowVersion: 1)
    ];
}
