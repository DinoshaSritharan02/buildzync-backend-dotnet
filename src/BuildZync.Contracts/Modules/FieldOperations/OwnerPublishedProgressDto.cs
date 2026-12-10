namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Owner published-only progress snapshot (M5-04).</summary>
public sealed record OwnerPublishedProgressDto(
    Guid ProjectId,
    Guid? MilestoneId,
    int PublishedProgressPercent,
    DateOnly AsOfDate);
