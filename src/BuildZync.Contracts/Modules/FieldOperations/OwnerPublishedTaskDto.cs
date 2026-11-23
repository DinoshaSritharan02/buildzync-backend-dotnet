namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Owner published-only task projection (M5-04). No PM-internal fields.</summary>
public sealed record OwnerPublishedTaskDto(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    string Title,
    string Status,
    int PublishedCompletionPct);
