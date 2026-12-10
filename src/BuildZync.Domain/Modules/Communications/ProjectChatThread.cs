namespace BuildZync.Domain.Modules.Communications;

/// <summary>Project chat thread (DB v3.2 T79).</summary>
public sealed record ProjectChatThread(
    Guid Id,
    Guid ProjectId,
    ChatThreadKind ThreadKind,
    ChatThreadVisibility Visibility,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt);
