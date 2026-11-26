namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>PM registers a workforce member record (no BuildZync login).</summary>
public sealed record WorkforceRegisterRequest(
    string FullName,
    string TradeType,
    long? DailyWageMinorUnits = null);
