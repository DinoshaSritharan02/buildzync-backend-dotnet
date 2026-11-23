namespace BuildZync.Domain.Modules.AdminGovernance;

public sealed record OrganisationRestrictionResult(
    PlatformOrganisationAccount Organisation,
    AdminAuditEvent AuditEvent,
    bool SessionsRevoked);
