using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Forecasting;

namespace BuildZync.Domain.Tests;

/// <summary>M4-08 — forecast-ready snapshots, integrity, baseline comparison; AI gated off.</summary>
public class TaskForecastSnapshotTests
{
    private static readonly Guid OrgId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid ProjectId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid MilestoneId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid UserId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid TaskA = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1");
    private static readonly Guid TaskB = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa2");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Baseline_Snapshot_Has_Integrity_Hash_And_Is_Baseline()
    {
        var created = TaskForecastSnapshotService.CreateBaseline(
            OrgId, ProjectId, UserId, Now, [Input(TaskA, 0), Input(TaskB, 10)]);

        Assert.True(created.IsSuccess);
        var snapshot = created.Value!;
        Assert.True(snapshot.Revision.IsBaseline);
        Assert.Equal(1, snapshot.Revision.RevisionNumber);
        Assert.Equal(snapshot.SnapshotId, snapshot.Revision.BaselineSnapshotId);
        Assert.True(ForecastSnapshotIntegrity.Verify(snapshot).IsSuccess);
    }

    [Fact]
    public void Tampered_Snapshot_Fails_Integrity()
    {
        var snapshot = TaskForecastSnapshotService.CreateBaseline(
            OrgId, ProjectId, UserId, Now, [Input(TaskA, 0)]).Value!;

        var tamperedEntry = snapshot.Tasks[0] with { CompletionPct = 99 };
        var tampered = snapshot with { Tasks = [tamperedEntry] };

        var verify = ForecastSnapshotIntegrity.Verify(tampered);
        Assert.False(verify.IsSuccess);
        Assert.Equal(ForecastSnapshotErrorCode.IntegrityMismatch, verify.Error!.Code);
    }

    [Fact]
    public void Baseline_Comparison_Is_Stable_And_Reports_Progress_Slip()
    {
        var baseline = TaskForecastSnapshotService.CreateBaseline(
            OrgId, ProjectId, UserId, Now,
            [
                Input(TaskA, 0, plannedEnd: new DateOnly(2026, 12, 1)),
                Input(TaskB, 0, plannedEnd: new DateOnly(2026, 12, 10))
            ]).Value!;

        var revision = TaskForecastSnapshotService.CreateRevision(
            baseline, UserId, Now.AddDays(7),
            [
                Input(TaskA, 40, plannedEnd: new DateOnly(2026, 12, 5)),
                Input(TaskB, 10, plannedEnd: new DateOnly(2026, 12, 10))
            ],
            expectedNextRevisionNumber: 2).Value!;

        var first = ForecastBaselineComparer.Compare(baseline, revision);
        var second = ForecastBaselineComparer.Compare(baseline, revision);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value!.CurrentContentHash, second.Value!.CurrentContentHash);
        Assert.False(first.Value.ContentUnchanged);

        var taskA = first.Value.TaskDeltas.Single(d => d.TaskId == TaskA);
        Assert.Equal(40, taskA.CompletionPctDelta);
        Assert.Equal(4, taskA.PlannedEndSlipDays);
    }

    [Fact]
    public void Identical_Revision_Reports_ContentUnchanged()
    {
        var inputs = new[] { Input(TaskA, 25), Input(TaskB, 50) };
        var baseline = TaskForecastSnapshotService.CreateBaseline(
            OrgId, ProjectId, UserId, Now, inputs).Value!;

        var revision = TaskForecastSnapshotService.CreateRevision(
            baseline, UserId, Now.AddHours(1), inputs, expectedNextRevisionNumber: 2).Value!;

        var comparison = ForecastBaselineComparer.Compare(baseline, revision).Value!;
        Assert.True(comparison.ContentUnchanged);
        Assert.Equal(baseline.Revision.ContentHash, comparison.CurrentContentHash);
    }

    [Fact]
    public void Ai_Forecast_Execution_Is_Blocked()
    {
        Assert.False(ForecastCapabilityGate.AiForecastsEnabled);

        var blocked = TaskForecastSnapshotService.RejectAiPredictionRequest();
        Assert.False(blocked.IsSuccess);
        Assert.Equal(ForecastSnapshotErrorCode.AiForecastDisabled, blocked.Error!.Code);
    }

    [Fact]
    public void Duplicate_Task_In_Inputs_Is_Rejected()
    {
        var result = TaskForecastSnapshotService.CreateBaseline(
            OrgId, ProjectId, UserId, Now,
            [Input(TaskA, 0), Input(TaskA, 10)]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ForecastSnapshotErrorCode.DuplicateTaskInSnapshot, result.Error!.Code);
    }

    [Fact]
    public void Hash_Is_Order_Independent()
    {
        var aThenB = ForecastSnapshotIntegrity.ComputeContentHash(
            ProjectId,
            [
                Entry(TaskA, 10),
                Entry(TaskB, 20)
            ]);
        var bThenA = ForecastSnapshotIntegrity.ComputeContentHash(
            ProjectId,
            [
                Entry(TaskB, 20),
                Entry(TaskA, 10)
            ]);

        Assert.Equal(aThenB, bThenA);
    }

    private static TaskForecastInput Input(
        Guid taskId,
        int pct,
        DateOnly? plannedEnd = null) =>
        new(
            taskId,
            ProjectId,
            MilestoneId,
            pct == 0 ? ProjectTaskStatus.NotStarted : ProjectTaskStatus.InProgress,
            pct,
            new DateOnly(2026, 11, 1),
            plannedEnd ?? new DateOnly(2026, 12, 1),
            BaselineCompletionDate: new DateOnly(2026, 12, 1),
            SourceRowVersion: 1);

    private static TaskForecastSnapshotEntry Entry(Guid taskId, int pct) =>
        new(
            taskId,
            MilestoneId,
            ProjectTaskStatus.InProgress,
            pct,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 1),
            1);
}
