using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

/// <summary>Deterministic content hash for snapshot integrity / reproducibility.</summary>
public static class ForecastSnapshotIntegrity
{
    public static string ComputeContentHash(
        Guid projectId,
        IEnumerable<TaskForecastSnapshotEntry> tasks)
    {
        var ordered = tasks
            .OrderBy(t => t.TaskId)
            .Select(FormatEntry);

        var payload = string.Join('\n', new[] { projectId.ToString("N") }.Concat(ordered));
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static ForecastSnapshotResult Verify(TaskForecastSnapshot snapshot)
    {
        var expected = ComputeContentHash(snapshot.ProjectId, snapshot.Tasks);
        if (!string.Equals(expected, snapshot.Revision.ContentHash, StringComparison.Ordinal))
        {
            return ForecastSnapshotResult.Fail(
                ForecastSnapshotErrorCode.IntegrityMismatch,
                $"Snapshot '{snapshot.SnapshotId}' content hash mismatch.");
        }

        return ForecastSnapshotResult.Ok();
    }

    private static string FormatEntry(TaskForecastSnapshotEntry t) =>
        string.Join('|',
            t.TaskId.ToString("N"),
            t.MilestoneId.ToString("N"),
            t.Status,
            t.CompletionPct.ToString(CultureInfo.InvariantCulture),
            t.PlannedStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            t.PlannedEndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            t.BaselineCompletionDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-",
            t.SourceRowVersion.ToString(CultureInfo.InvariantCulture));
}
