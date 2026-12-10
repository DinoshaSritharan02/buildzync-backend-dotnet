namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Private labour rate receipt (M6-04). Firm-private; Owner projections omit wages.</summary>
public sealed record LabourRateDto(
    Guid WorkforceMemberId,
    Guid OrganisationId,
    long DailyWageMinorUnits);
