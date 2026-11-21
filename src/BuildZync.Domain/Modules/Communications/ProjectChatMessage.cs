namespace BuildZync.Domain.Modules.Communications;

/// <summary>
/// Append-only chat message (DB v3.2 T80).
/// Edits never mutate prior rows — revisions are new messages with <see cref="RevisesMessageId"/>.
/// </summary>
public sealed record ProjectChatMessage(
    Guid Id,
    Guid ThreadId,
    Guid ProjectId,
    Guid SenderUserId,
    string BodyText,
    string? SourceLocale,
    string? AiTranslationJson,
    Guid? AttachmentFileId,
    Guid? RevisesMessageId,
    int SequenceNo,
    int RevisionNo,
    DateTimeOffset SentAt);
