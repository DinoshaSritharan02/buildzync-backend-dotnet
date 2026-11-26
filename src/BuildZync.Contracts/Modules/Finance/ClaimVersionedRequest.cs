namespace BuildZync.Contracts.Modules.Finance;

/// <summary>Optimistic concurrency for claim submit / Owner decision.</summary>
public sealed record ClaimVersionedRequest(
    long ExpectedRowVersion,
    string? Decision = null,
    string? RejectionReason = null);
