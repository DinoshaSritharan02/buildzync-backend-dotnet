namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>Versioned handover checklist item (M8-01 package assembly).</summary>
public sealed record HandoverChecklistItem(
    Guid Id,
    string Code,
    string Title,
    bool IsRequired,
    bool IsCompleted,
    DateTimeOffset? CompletedAt);
