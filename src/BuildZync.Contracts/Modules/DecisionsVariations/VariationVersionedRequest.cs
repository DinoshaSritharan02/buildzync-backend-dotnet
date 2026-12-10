namespace BuildZync.Contracts.Modules.DecisionsVariations;

/// <summary>Optimistic concurrency for variation propose/approve/reject/apply.</summary>
public sealed record VariationVersionedRequest(
    long ExpectedRowVersion,
    int? ExpectedProposalVersion = null,
    string? RejectionReason = null);
