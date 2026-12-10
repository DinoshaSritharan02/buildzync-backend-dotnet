namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Ordered chat message summary (M6-16). Append-only; revisions are separate rows.</summary>
public sealed record ChatMessageSummaryDto(
    Guid MessageId,
    Guid ThreadId,
    Guid ProjectId,
    Guid SenderUserId,
    string BodyText,
    int SequenceNo,
    int RevisionNo,
    Guid? RevisesMessageId,
    DateTimeOffset SentAt);
