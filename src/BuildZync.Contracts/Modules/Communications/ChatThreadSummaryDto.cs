namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Project chat thread visible to the calling role.</summary>
public sealed record ChatThreadSummaryDto(
    Guid ThreadId,
    Guid ProjectId,
    string ThreadKind,
    string Visibility,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt);
