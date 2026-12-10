using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.Features.FieldOperations;

/// <summary>Internal source rows for Owner published projections (not wire DTOs).</summary>
public sealed record OwnerTaskSource(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    string Title,
    string Status,
    int CompletionPct,
    bool PublishedToOwner,
    long? InternalLabourRateMinorUnits,
    long? InternalCostMinorUnits,
    long? WageTotalMinorUnits);

public sealed record OwnerProgressSource(
    Guid ProjectId,
    Guid? MilestoneId,
    int InternalReportedProgressPercent,
    int PublishedProgressPercent,
    DateOnly AsOfDate,
    bool PublishedToOwner,
    long? InternalCostToDateMinorUnits);

public sealed record OwnerEvidenceSource(
    Guid EvidenceId,
    Guid TaskId,
    Guid ProjectId,
    Guid FileAssetId,
    string ObjectKey,
    EvidenceReviewState ReviewState,
    int EvidenceVersion,
    DateTimeOffset? PublishedAt,
    long? InternalCaptureCostMinorUnits);

public sealed record OwnerDailyReportSource(
    Guid ReportId,
    Guid ProjectId,
    DateOnly ReportDate,
    string SummaryOfWork,
    int LabourHeadcount,
    DailyReportStatus Status,
    DateTimeOffset? PublishedAt,
    string? PmInternalNotes);
