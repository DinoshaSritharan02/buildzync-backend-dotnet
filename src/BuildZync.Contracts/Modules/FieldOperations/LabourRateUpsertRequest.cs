namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>PM upserts a private daily wage for a workforce member (M6-04). Never Owner-projected.</summary>
public sealed record LabourRateUpsertRequest(long DailyWageMinorUnits);
