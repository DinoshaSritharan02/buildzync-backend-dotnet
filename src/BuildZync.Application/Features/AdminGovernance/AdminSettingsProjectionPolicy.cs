using System.Reflection;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Features.AdminGovernance;

/// <summary>M7-06 Admin settings projections — versioned, no privilege/commercial leakage.</summary>
public sealed class AdminSettingsProjectionPolicy
{
    public AdminOperationalSettingDto Project(ActorContext actor, AdminOperationalSetting setting)
    {
        if (!actor.IsPlatformAdminWithMfa)
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for settings projections.");
        }

        return new AdminOperationalSettingDto(
            setting.Id,
            setting.SettingKey,
            setting.Kind.ToString(),
            setting.ValueText,
            setting.RowVersion,
            setting.PolicyVersion,
            setting.IsActive,
            setting.UpdatedAt);
    }

    public AdminAnnouncementAuditViewDto ProjectAudit(ActorContext actor, AdminAuditEvent auditEvent)
    {
        if (!actor.IsPlatformAdminWithMfa)
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for settings audit projections.");
        }

        return new AdminAnnouncementAuditViewDto(
            auditEvent.Id,
            auditEvent.Category.ToString(),
            auditEvent.Action,
            auditEvent.ActorUserId,
            auditEvent.SubjectId,
            auditEvent.SubjectVersion,
            auditEvent.Summary,
            auditEvent.OccurredAt);
    }

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type dtoType)
    {
        var leaks = new List<string>();
        foreach (var property in dtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksPrivate(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksPrivate(string name) =>
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Privilege", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("SupplierPortal", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Financial", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Chat", StringComparison.OrdinalIgnoreCase);
}
