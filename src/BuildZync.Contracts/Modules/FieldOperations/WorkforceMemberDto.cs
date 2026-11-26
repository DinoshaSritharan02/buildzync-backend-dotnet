namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Workforce registry row — workers are records only (no UserId/login).</summary>
public sealed record WorkforceMemberDto(
    Guid WorkforceMemberId,
    Guid OrganisationId,
    string FullName,
    string TradeType,
    bool IsActive);
