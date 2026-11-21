namespace BuildZync.Domain.Modules.AdminGovernance;

public sealed record AccountRestrictionResult(
    PlatformUserAccount Account,
    AdminAuditEvent AuditEvent,
    bool SessionsRevoked);
