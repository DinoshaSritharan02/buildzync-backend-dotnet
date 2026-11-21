namespace BuildZync.Contracts.Modules.Documents;

/// <summary>Document revision summary (M6-05). Upload ≠ PM publication — PublishedToOwner is explicit.</summary>
public sealed record DocumentRevisionSummaryDto(
    Guid DocumentId,
    Guid ProjectId,
    string Title,
    string RevisionLabel,
    bool PublishedToOwner);
