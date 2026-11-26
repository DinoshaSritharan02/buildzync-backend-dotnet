namespace BuildZync.Contracts.Modules.DecisionsVariations;

/// <summary>PM applies an Owner-approved variation to the contract baseline (once only).</summary>
public sealed record VariationBaselineApplyRequest(
    Guid AgreementId,
    long ExpectedRowVersion);
