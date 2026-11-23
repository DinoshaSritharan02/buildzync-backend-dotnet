using System.Net;
using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// M7-06 Admin settings and operational policy edits with audit/version control.
/// Exact row_version required; unauthorized writes and privilege escalation denied.
/// </summary>
public static class AdminSettingsService
{
    /// <summary>
    /// Keys that must never be written via Admin settings (FEATURE_GATED / security).
    /// Category toggles must not enable Supplier Portal or commercial authority.
    /// </summary>
    private static readonly HashSet<string> ForbiddenSettingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "supplierPortalEnabled",
        "supplier_portal_enabled",
        "ownPrivilegeElevation",
        "privilegeEscalation",
        "commercialAuthorityGrant",
        "grantPmFinancialAuthority",
        "vaultAccessGrant",
        "privateChatAccessGrant"
    };

    public static AdminGovernanceResult<AdminSettingsEditResult> Create(
        ActorContext actor,
        string settingKey,
        AdminSettingKind kind,
        string valueText,
        DateTimeOffset createdAt,
        Guid? settingId = null,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWriter(actor);
        if (!gate.IsSuccess)
            return FailEdit(gate.Error!);

        var keyCheck = EnsureAllowedKey(settingKey);
        if (!keyCheck.IsSuccess)
            return FailEdit(keyCheck.Error!);

        if (string.IsNullOrWhiteSpace(valueText))
        {
            return AdminGovernanceResult<AdminSettingsEditResult>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "valueText is required.");
        }

        var escaped = EscapeTemplateTokens(valueText.Trim());
        var setting = new AdminOperationalSetting(
            settingId ?? Guid.NewGuid(),
            settingKey.Trim(),
            kind,
            escaped,
            RowVersion: 1,
            PolicyVersion: 1,
            IsActive: true,
            actor.UserId,
            createdAt,
            actor.UserId,
            createdAt);

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.SettingsCreate,
            "SETTINGS_CREATE",
            actor.UserId,
            setting.Id,
            (int)setting.RowVersion,
            $"Created setting '{setting.SettingKey}' policy v{setting.PolicyVersion}.",
            createdAt);

        return AdminGovernanceResult<AdminSettingsEditResult>.Ok(
            new AdminSettingsEditResult(setting, audit));
    }

    public static AdminGovernanceResult<AdminSettingsEditResult> Update(
        ActorContext actor,
        AdminOperationalSetting setting,
        long expectedRowVersion,
        string valueText,
        DateTimeOffset updatedAt,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWriter(actor);
        if (!gate.IsSuccess)
            return FailEdit(gate.Error!);

        var version = EnsureRowVersion(setting, expectedRowVersion);
        if (!version.IsSuccess)
            return FailEdit(version.Error!);

        if (!setting.IsActive)
        {
            return AdminGovernanceResult<AdminSettingsEditResult>.Fail(
                AdminGovernanceErrorCode.InvalidState,
                $"Setting '{setting.SettingKey}' is inactive and cannot be edited.");
        }

        var keyCheck = EnsureAllowedKey(setting.SettingKey);
        if (!keyCheck.IsSuccess)
            return FailEdit(keyCheck.Error!);

        if (string.IsNullOrWhiteSpace(valueText))
        {
            return AdminGovernanceResult<AdminSettingsEditResult>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "valueText is required.");
        }

        var escaped = EscapeTemplateTokens(valueText.Trim());
        var policyBumped = !string.Equals(setting.ValueText, escaped, StringComparison.Ordinal);

        var updated = setting with
        {
            ValueText = escaped,
            RowVersion = setting.RowVersion + 1,
            PolicyVersion = policyBumped ? setting.PolicyVersion + 1 : setting.PolicyVersion,
            UpdatedByUserId = actor.UserId,
            UpdatedAt = updatedAt
        };

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.SettingsUpdate,
            "SETTINGS_UPDATE",
            actor.UserId,
            updated.Id,
            (int)updated.RowVersion,
            $"Updated setting '{updated.SettingKey}' to policy v{updated.PolicyVersion} (row_version {updated.RowVersion}).",
            updatedAt);

        return AdminGovernanceResult<AdminSettingsEditResult>.Ok(
            new AdminSettingsEditResult(updated, audit));
    }

    public static AdminGovernanceResult<AdminSettingsEditResult> Deactivate(
        ActorContext actor,
        AdminOperationalSetting setting,
        long expectedRowVersion,
        DateTimeOffset deactivatedAt,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWriter(actor);
        if (!gate.IsSuccess)
            return FailEdit(gate.Error!);

        var version = EnsureRowVersion(setting, expectedRowVersion);
        if (!version.IsSuccess)
            return FailEdit(version.Error!);

        if (!setting.IsActive)
        {
            return AdminGovernanceResult<AdminSettingsEditResult>.Fail(
                AdminGovernanceErrorCode.InvalidState,
                $"Setting '{setting.SettingKey}' is already inactive.");
        }

        var updated = setting with
        {
            IsActive = false,
            RowVersion = setting.RowVersion + 1,
            UpdatedByUserId = actor.UserId,
            UpdatedAt = deactivatedAt
        };

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.SettingsDeactivate,
            "SETTINGS_DEACTIVATE",
            actor.UserId,
            updated.Id,
            (int)updated.RowVersion,
            $"Deactivated setting '{updated.SettingKey}' at row_version {updated.RowVersion}.",
            deactivatedAt);

        return AdminGovernanceResult<AdminSettingsEditResult>.Ok(
            new AdminSettingsEditResult(updated, audit));
    }

    /// <summary>
    /// Own-account profile settings must never elevate Admin privileges (ADM-FR-SET).
    /// </summary>
    public static AdminGovernanceResult<object> RejectPrivilegeEscalation(
        ActorContext actor,
        string attemptedPrivilegeKey)
    {
        if (actor.Role != ActorRole.PlatformAdmin)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.UnauthorizedWrite,
                $"Role {actor.Role} cannot write Admin settings.");
        }

        return AdminGovernanceResult<object>.Fail(
            AdminGovernanceErrorCode.PrivilegeEscalationDenied,
            $"Own-account settings cannot elevate privilege '{attemptedPrivilegeKey}'.");
    }

    public static bool IsForbiddenSettingKey(string settingKey) =>
        !string.IsNullOrWhiteSpace(settingKey) &&
        ForbiddenSettingKeys.Contains(settingKey.Trim());

    /// <summary>
    /// Server-side token escaping for notification templates / policy text (ADM-FR-SET).
    /// </summary>
    public static string EscapeTemplateTokens(string raw)
    {
        var encoded = WebUtility.HtmlEncode(raw);
        return encoded
            .Replace("{{", "{ {", StringComparison.Ordinal)
            .Replace("}}", "} }", StringComparison.Ordinal);
    }

    private static AdminGovernanceResult<object> EnsureAdminWriter(ActorContext actor)
    {
        if (actor.Role != ActorRole.PlatformAdmin)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.UnauthorizedWrite,
                $"Role {actor.Role} is not authorised to write Admin settings.");
        }

        if (!actor.MfaVerified)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.MfaRequired,
                "Platform Admin MFA is required for settings writes.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    private static AdminGovernanceResult<object> EnsureAllowedKey(string settingKey)
    {
        if (string.IsNullOrWhiteSpace(settingKey))
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "settingKey is required.");
        }

        if (IsForbiddenSettingKey(settingKey))
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.FeatureGated,
                $"Setting key '{settingKey}' is FEATURE_GATED / denied (no Supplier Portal or privilege grants).");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    private static AdminGovernanceResult<object> EnsureRowVersion(
        AdminOperationalSetting setting,
        long expectedRowVersion)
    {
        if (expectedRowVersion != setting.RowVersion)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.StaleVersion,
                $"Settings version conflict: expected row_version {expectedRowVersion}, actual {setting.RowVersion}.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    private static AdminAuditEvent NewAudit(
        Guid? auditId,
        AdminAuditCategory category,
        string action,
        Guid actorUserId,
        Guid? subjectId,
        int? subjectVersion,
        string summary,
        DateTimeOffset occurredAt) =>
        new(
            auditId ?? Guid.NewGuid(),
            category,
            action,
            actorUserId,
            subjectId,
            subjectVersion,
            summary,
            occurredAt);

    private static AdminGovernanceResult<AdminSettingsEditResult> FailEdit(AdminGovernanceError error) =>
        AdminGovernanceResult<AdminSettingsEditResult>.Fail(error.Code, error.Message);
}
