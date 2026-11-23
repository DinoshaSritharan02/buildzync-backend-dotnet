namespace BuildZync.Domain.Modules.AdminGovernance;

public sealed record AdminSettingsEditResult(
    AdminOperationalSetting Setting,
    AdminAuditEvent AuditEvent);
