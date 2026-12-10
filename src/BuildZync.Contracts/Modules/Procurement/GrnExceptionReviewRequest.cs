namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>PM resolves a GRN quantity exception without rewriting physical attestation.</summary>
public sealed record GrnExceptionReviewRequest(string ResolutionNote);
