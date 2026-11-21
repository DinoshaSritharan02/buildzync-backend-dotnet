using System.Reflection;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.Features.FieldOperations;

/// <summary>
/// M5-04 Owner published-only task/progress/evidence/daily-report projections.
/// Unpublished snapshots never appear; PM-internal wages/rates/costs/notes are stripped.
/// </summary>
public sealed class OwnerPublishedProjectionPolicy
{
    public OwnerPublishedTaskDto? ProjectTask(ActorContext owner, OwnerTaskSource source)
    {
        EnsureOwnerAssigned(owner, source.ProjectId);
        if (!source.PublishedToOwner)
            return null;

        return new OwnerPublishedTaskDto(
            source.TaskId,
            source.ProjectId,
            source.MilestoneId,
            source.Title,
            source.Status,
            source.CompletionPct);
    }

    public IReadOnlyList<OwnerPublishedTaskDto> ProjectTasks(
        ActorContext owner,
        IEnumerable<OwnerTaskSource> sources) =>
        sources
            .Select(s => ProjectTask(owner, s))
            .Where(dto => dto is not null)
            .Select(dto => dto!)
            .ToList();

    public OwnerPublishedProgressDto? ProjectProgress(ActorContext owner, OwnerProgressSource source)
    {
        EnsureOwnerAssigned(owner, source.ProjectId);
        if (!source.PublishedToOwner)
            return null;

        return new OwnerPublishedProgressDto(
            source.ProjectId,
            source.MilestoneId,
            source.PublishedProgressPercent,
            source.AsOfDate);
    }

    public OwnerPublishedEvidenceDto? ProjectEvidence(ActorContext owner, OwnerEvidenceSource source)
    {
        EnsureOwnerAssigned(owner, source.ProjectId);
        if (source.ReviewState != EvidenceReviewState.Published || source.PublishedAt is null)
            return null;

        return new OwnerPublishedEvidenceDto(
            source.EvidenceId,
            source.TaskId,
            source.ProjectId,
            source.FileAssetId,
            source.EvidenceVersion,
            source.PublishedAt.Value);
    }

    public IReadOnlyList<OwnerPublishedEvidenceDto> ProjectEvidenceList(
        ActorContext owner,
        IEnumerable<OwnerEvidenceSource> sources) =>
        sources
            .Select(s => ProjectEvidence(owner, s))
            .Where(dto => dto is not null)
            .Select(dto => dto!)
            .ToList();

    public OwnerPublishedDailyReportDto? ProjectDailyReport(
        ActorContext owner,
        OwnerDailyReportSource source)
    {
        EnsureOwnerAssigned(owner, source.ProjectId);
        if (source.Status != DailyReportStatus.Published || source.PublishedAt is null)
            return null;

        return new OwnerPublishedDailyReportDto(
            source.ReportId,
            source.ProjectId,
            source.ReportDate,
            source.SummaryOfWork,
            source.LabourHeadcount,
            source.PublishedAt.Value);
    }

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type ownerDtoType)
    {
        var leaks = new List<string>();
        foreach (var property in ownerDtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksLikePmInternal(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksLikePmInternal(string name) =>
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Rate", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Cost", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Margin", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("ObjectKey", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Internal", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("PmInternal", StringComparison.OrdinalIgnoreCase);

    private static void EnsureOwnerAssigned(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            throw new UnauthorizedAccessException(
                $"Actor role {actor.Role} cannot use Owner published projections.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            throw new UnauthorizedAccessException(
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }
    }
}
