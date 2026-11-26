namespace BuildZync.Contracts.Modules.DecisionsVariations;

/// <summary>PM or Owner creates a formal variation draft.</summary>
public sealed record VariationCreateRequest(
    string RequestCode,
    string Title,
    string Description,
    long CostImpactMinorUnits,
    int TimeImpactDays);
