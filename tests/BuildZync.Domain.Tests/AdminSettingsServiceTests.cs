using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M7-06 — Admin settings + versioned policy edits.
/// Acceptance: settings version conflict and unauthorized writes.
/// </summary>
public class AdminSettingsServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Create_And_Update_Bump_RowVersion_And_Emit_Audit()
    {
        var created = AdminSettingsService.Create(
            Admin(),
            "public.privacy_policy",
            AdminSettingKind.PublicPolicyDocument,
            "Privacy policy body v1",
            Now).Value!;

        Assert.Equal(1, created.Setting.RowVersion);
        Assert.Equal(1, created.Setting.PolicyVersion);
        Assert.Equal("SETTINGS_CREATE", created.AuditEvent.Action);

        var updated = AdminSettingsService.Update(
            Admin(),
            created.Setting,
            expectedRowVersion: 1,
            "Privacy policy body v2",
            Now.AddMinutes(5)).Value!;

        Assert.Equal(2, updated.Setting.RowVersion);
        Assert.Equal(2, updated.Setting.PolicyVersion);
        Assert.Equal("SETTINGS_UPDATE", updated.AuditEvent.Action);
        Assert.Contains("row_version 2", updated.AuditEvent.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Stale_RowVersion_Causes_Settings_Version_Conflict()
    {
        var created = AdminSettingsService.Create(
            Admin(),
            "notif.welcome_template",
            AdminSettingKind.NotificationTemplate,
            "Hello {{name}}",
            Now).Value!;

        var first = AdminSettingsService.Update(
            Admin(), created.Setting, 1, "Hello world", Now.AddMinutes(1)).Value!;

        var stale = AdminSettingsService.Update(
            Admin(), first.Setting, expectedRowVersion: 1, "stale write", Now.AddMinutes(2));

        Assert.False(stale.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.StaleVersion, stale.Error!.Code);
        Assert.Contains("version conflict", stale.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Unauthorized_Writes_Are_Rejected()
    {
        var pm = AdminSettingsService.Create(
            Pm(),
            "public.terms",
            AdminSettingKind.PublicPolicyDocument,
            "Terms",
            Now);
        Assert.Equal(AdminGovernanceErrorCode.UnauthorizedWrite, pm.Error!.Code);

        var noMfa = AdminSettingsService.Create(
            Admin() with { MfaVerified = false },
            "public.terms",
            AdminSettingKind.PublicPolicyDocument,
            "Terms",
            Now);
        Assert.Equal(AdminGovernanceErrorCode.MfaRequired, noMfa.Error!.Code);
    }

    [Theory]
    [InlineData("supplierPortalEnabled")]
    [InlineData("commercialAuthorityGrant")]
    [InlineData("vaultAccessGrant")]
    [InlineData("ownPrivilegeElevation")]
    public void Forbidden_Keys_Are_Feature_Gated(string key)
    {
        Assert.True(AdminSettingsService.IsForbiddenSettingKey(key));

        var result = AdminSettingsService.Create(
            Admin(), key, AdminSettingKind.OperationalToggle, "true", Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.FeatureGated, result.Error!.Code);
    }

    [Fact]
    public void Privilege_Escalation_Via_Own_Settings_Is_Denied()
    {
        var denied = AdminSettingsService.RejectPrivilegeEscalation(Admin(), "superAdmin");
        Assert.Equal(AdminGovernanceErrorCode.PrivilegeEscalationDenied, denied.Error!.Code);

        var pmDenied = AdminSettingsService.RejectPrivilegeEscalation(Pm(), "admin");
        Assert.Equal(AdminGovernanceErrorCode.UnauthorizedWrite, pmDenied.Error!.Code);
    }

    [Fact]
    public void Template_Tokens_Are_Escaped_Server_Side()
    {
        var created = AdminSettingsService.Create(
            Admin(),
            "notif.alert",
            AdminSettingKind.NotificationTemplate,
            "<b>Hello</b> {{user}}",
            Now).Value!;

        Assert.DoesNotContain("{{", created.Setting.ValueText, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", created.Setting.ValueText, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;", created.Setting.ValueText, StringComparison.Ordinal);
        Assert.Contains("{ {user} }", created.Setting.ValueText, StringComparison.Ordinal);
    }

    [Fact]
    public void Deactivate_Requires_Exact_Version_And_Is_Audited()
    {
        var created = AdminSettingsService.Create(
            Admin(),
            "taxonomy.masonry",
            AdminSettingKind.TradeCategoryTaxonomy,
            "Masonry",
            Now).Value!;

        var stale = AdminSettingsService.Deactivate(Admin(), created.Setting, 99, Now.AddMinutes(1));
        Assert.Equal(AdminGovernanceErrorCode.StaleVersion, stale.Error!.Code);

        var deactivated = AdminSettingsService.Deactivate(
            Admin(), created.Setting, 1, Now.AddMinutes(1)).Value!;

        Assert.False(deactivated.Setting.IsActive);
        Assert.Equal(2, deactivated.Setting.RowVersion);
        Assert.Equal("SETTINGS_DEACTIVATE", deactivated.AuditEvent.Action);

        var editInactive = AdminSettingsService.Update(
            Admin(), deactivated.Setting, 2, "nope", Now.AddMinutes(2));
        Assert.Equal(AdminGovernanceErrorCode.InvalidState, editInactive.Error!.Code);
    }

    private static ActorContext Admin() =>
        new(
            Guid.Parse("99999999-9999-4999-8999-999999999999"),
            ActorRole.PlatformAdmin,
            null,
            [],
            MfaVerified: true);

    private static ActorContext Pm() =>
        new(
            Guid.Parse("44444444-4444-4444-8444-444444444444"),
            ActorRole.ContractorPm,
            Guid.Parse("22222222-2222-4222-8222-222222222222"),
            [Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa")],
            MfaVerified: false);
}
