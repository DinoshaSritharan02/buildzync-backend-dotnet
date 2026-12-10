using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Domain.Modules.Shared;

public sealed record MilestoneProgressMetrics(
    string MilestoneId,
    double ReportedProgress,
    double AcceptedProgress,
    double ReportedFraction,
    double AcceptedFraction,
    int TotalTaskCount,
    int PublishedTaskCount,
    int AcceptedTaskCount);

public sealed record ProjectProgressMetrics(
    double ReportedProgress,
    double AcceptedProgress,
    double ReportedFraction,
    double AcceptedFraction,
    IReadOnlyDictionary<string, MilestoneProgressMetrics> ByMilestone);

/// <summary>
/// Single weighted project &amp; milestone progress calculator shared across Owner and Contractor APIs.
/// Eliminates the denominator bug where publishing a single 100% task inflates project progress to 100%,
/// weights milestones by WeightPercentage when configured, and removes hardcoded 30%/20% fallbacks.
/// </summary>
public static class ProjectProgressCalculator
{
    public static ProjectProgressMetrics Compute(
        string? projectStatus,
        IReadOnlyCollection<Milestone> milestones,
        IReadOnlyCollection<ProjectTask> allTasks,
        bool ownerPublishedOnly = false)
    {
        var isClosed = ExecutionStatusNormalizer.IsProjectClosed(projectStatus);
        var tasksByMilestone = allTasks
            .GroupBy(t => t.MilestoneId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var byMilestone = new Dictionary<string, MilestoneProgressMetrics>(StringComparer.Ordinal);
        foreach (var ms in milestones)
        {
            tasksByMilestone.TryGetValue(ms.Id, out var msTasks);
            msTasks ??= [];

            var totalCount = msTasks.Count;
            var pubCount = msTasks.Count(t => t.PublishedToOwner);
            var accCount = msTasks.Count(t => t.OwnerAccepted && (!ownerPublishedOnly || t.PublishedToOwner));

            double msReported;
            double msAccepted;

            if (isClosed)
            {
                msReported = 100.0;
                msAccepted = 100.0;
            }
            else if (totalCount == 0)
            {
                var msDone = ExecutionStatusNormalizer.ParseMilestoneStatus(ms.Status) == MilestoneStatus.CompletedAccepted;
                msReported = msDone ? 100.0 : 0.0;
                msAccepted = msDone ? 100.0 : 0.0;
            }
            else if (ownerPublishedOnly)
            {
                msReported = msTasks.Sum(t => t.PublishedToOwner ? Math.Clamp(t.CompletionPct, 0, 100) : 0.0) / totalCount;
                msAccepted = accCount * 100.0 / totalCount;
            }
            else
            {
                msReported = msTasks.Average(t => (double)Math.Clamp(t.CompletionPct, 0, 100));
                msAccepted = accCount * 100.0 / totalCount;
            }

            msReported = Math.Round(Math.Clamp(msReported, 0.0, 100.0), 1);
            msAccepted = Math.Round(Math.Clamp(msAccepted, 0.0, 100.0), 1);
            byMilestone[ms.Id] = new MilestoneProgressMetrics(
                ms.Id,
                msReported,
                msAccepted,
                Math.Round(msReported / 100.0, 4),
                Math.Round(msAccepted / 100.0, 4),
                totalCount,
                pubCount,
                accCount);
        }

        double overallReported;
        double overallAccepted;

        if (isClosed)
        {
            overallReported = 100.0;
            overallAccepted = 100.0;
        }
        else if (milestones.Count > 0)
        {
            var positiveWeightSum = milestones.Where(m => m.WeightPercentage > 0m).Sum(m => (double)m.WeightPercentage);
            var useExplicitWeights = positiveWeightSum > 0.0;

            if (useExplicitWeights)
            {
                var repWeighted = 0.0;
                var accWeighted = 0.0;
                foreach (var ms in milestones)
                {
                    var w = ms.WeightPercentage > 0m ? (double)ms.WeightPercentage : 0.0;
                    if (w <= 0.0) continue;
                    var mMetrics = byMilestone[ms.Id];
                    repWeighted += mMetrics.ReportedProgress * w;
                    accWeighted += mMetrics.AcceptedProgress * w;
                }
                overallReported = repWeighted / positiveWeightSum;
                overallAccepted = accWeighted / positiveWeightSum;
            }
            else if (allTasks.Count > 0)
            {
                overallReported = ownerPublishedOnly
                    ? allTasks.Sum(t => t.PublishedToOwner ? Math.Clamp(t.CompletionPct, 0, 100) : 0.0) / allTasks.Count
                    : allTasks.Average(t => (double)Math.Clamp(t.CompletionPct, 0, 100));
                overallAccepted = allTasks.Count(t => t.OwnerAccepted && (!ownerPublishedOnly || t.PublishedToOwner)) * 100.0 / allTasks.Count;
            }
            else
            {
                overallReported = milestones.Average(m => byMilestone[m.Id].ReportedProgress);
                overallAccepted = milestones.Average(m => byMilestone[m.Id].AcceptedProgress);
            }
        }
        else if (allTasks.Count > 0)
        {
            overallReported = ownerPublishedOnly
                ? allTasks.Sum(t => t.PublishedToOwner ? Math.Clamp(t.CompletionPct, 0, 100) : 0.0) / allTasks.Count
                : allTasks.Average(t => (double)Math.Clamp(t.CompletionPct, 0, 100));
            overallAccepted = allTasks.Count(t => t.OwnerAccepted && (!ownerPublishedOnly || t.PublishedToOwner)) * 100.0 / allTasks.Count;
        }
        else
        {
            overallReported = 0.0;
            overallAccepted = 0.0;
        }

        overallReported = Math.Round(Math.Clamp(overallReported, 0.0, 100.0), 1);
        overallAccepted = Math.Round(Math.Clamp(overallAccepted, 0.0, 100.0), 1);

        return new ProjectProgressMetrics(
            overallReported,
            overallAccepted,
            Math.Round(overallReported / 100.0, 4),
            Math.Round(overallAccepted / 100.0, 4),
            byMilestone);
    }
}
