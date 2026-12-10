namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>
/// Non-login workforce registry row (DB v3.2 T24).
/// Workers are records only — no <c>UserId</c> / no BuildZync account.
/// </summary>
public sealed record WorkforceMember(
    Guid Id,
    Guid OrganisationId,
    string FullName,
    string TradeType,
    bool IsActive);
