namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>
/// PM-confidential daily wage (DB v3.2 T24 <c>daily_wage_minor_units</c>).
/// Never project to Owner/Supervisor/Admin.
/// </summary>
public sealed record PrivateLabourRate(
    Guid WorkforceMemberId,
    Guid OrganisationId,
    long DailyWageMinorUnits);
