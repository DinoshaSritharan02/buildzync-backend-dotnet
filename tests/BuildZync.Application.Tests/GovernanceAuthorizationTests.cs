using System.Text.Json;
using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Tests;

/// <summary>
/// M1-08 / BZSTD-34 — reusable governance authorization tests consuming Dev1 roles
/// (<see cref="BuildZync.Application.Identity.SessionRules"/> + Domain actor roles)
/// and metadata-only Admin projections.
/// </summary>
public class GovernanceAuthorizationTests
{
    private readonly AdminMetadataProjectionPolicy _metadata = new();

    private const string PrivateContractAmountMarker = "PRIVATE_CONTRACT_AMOUNT_MARKER";
    private const string PrivateBankReferenceMarker = "PRIVATE_BANK_REFERENCE_MARKER";
    private const string PrivateOwnerContactMarker = "PRIVATE_OWNER_CONTACT_MARKER";
    private const string PrivateCompanyVaultMarker = "PRIVATE_COMPANY_VAULT_MARKER";
    private const string PrivateSiteAddressMarker = "PRIVATE_SITE_ADDRESS_MARKER";

    [Fact]
    public void GOV_AUTH_01_Valid_Admin_With_Mfa_May_Read_Metadata()
    {
        var principal = GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.PlatformAdminWithMfa());
        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(principal);

        Assert.True(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.None, decision.Failure);

        var dto = _metadata.CreateSafeDashboard(principal.Actor!, 10, 4, 2, "30d");
        Assert.Equal(10, dto.TotalNonAdminUsers);
        AssertNoMarkerLeakage(JsonSerializer.Serialize(dto));
    }

    [Fact]
    public void GOV_AUTH_02_Unauthenticated_Is_Denied()
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
            GovernancePrincipal.Unauthenticated());

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.Unauthenticated, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_03_Owner_Cannot_Access_Admin_Governance()
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
            GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.Owner()));

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.RoleDenied, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_04_ContractorPm_Cannot_Access_Admin_Governance()
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateGovernanceWrite(
            GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.ContractorPm()));

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.RoleDenied, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_05_SiteSupervisor_Cannot_Access_Admin_Governance()
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
            GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.AssignedSupervisor()));

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.RoleDenied, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_06_Admin_Without_Mfa_Is_Denied()
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
            GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.PlatformAdminWithoutMfa()));

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.MfaRequired, decision.Failure);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void GOV_AUTH_07_Expired_Or_Revoked_Admin_Session_Is_Denied(bool expired, bool revoked)
    {
        var principal = GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.PlatformAdminWithMfa()) with
        {
            SessionExpired = expired,
            SessionRevoked = revoked
        };

        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(principal);

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.SessionInactive, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_07b_TokenVersion_Mismatch_Is_Denied()
    {
        var principal = GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.PlatformAdminWithMfa()) with
        {
            PresentedTokenVersion = 1,
            CurrentTokenVersion = 2
        };

        var decision = GovernanceAuthorizationEvaluator.EvaluateGovernanceWrite(principal);

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.SessionInactive, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_08_Suspended_Admin_Is_Denied()
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
            GovernancePrincipal.FromActor(
                ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
                PlatformAccountStatus.Suspended));

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.ActorSuspended, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_09_Client_Tenant_Manipulation_Does_Not_Expand_Authority()
    {
        var foreignOrg = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var foreignProject = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");

        var admin = ActiveProjectSyntheticFixture.PlatformAdminWithMfa() with
        {
            OrganisationId = SyntheticFixtureIds.OrganisationId,
            AssignedProjectIds = [SyntheticFixtureIds.ProjectId]
        };

        var decision = GovernanceAuthorizationEvaluator.EvaluateTenantOrResourceAccess(
            GovernancePrincipal.FromActor(admin),
            clientSuppliedOrganisationId: foreignOrg,
            clientSuppliedProjectId: foreignProject);

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.TenantScopeDenied, decision.Failure);
    }

    [Theory]
    [InlineData(ActorRole.ProjectOwner)]
    [InlineData(ActorRole.ContractorPm)]
    [InlineData(ActorRole.SiteSupervisor)]
    public void GOV_AUTH_10_Admin_Cannot_Take_Owner_Pm_Or_Supervisor_Business_Action(ActorRole businessRole)
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateBusinessImpersonation(
            GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.PlatformAdminWithMfa()),
            businessRole);

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.BusinessActionDenied, decision.Failure);
    }

    [Fact]
    public void GOV_AUTH_11_Unauthorized_Probe_Hides_Restricted_Object()
    {
        var decision = GovernanceAuthorizationEvaluator.EvaluateTenantOrResourceAccess(
            GovernancePrincipal.FromActor(ActiveProjectSyntheticFixture.Owner()),
            clientSuppliedOrganisationId: null,
            clientSuppliedProjectId: null,
            restrictedObjectId: Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"));

        Assert.False(decision.Allowed);
        Assert.Equal(GovernanceAuthFailure.ResourceHidden, decision.Failure);
        Assert.Equal(GovernanceAuthorizationEvaluator.HiddenResourceReason, decision.Reason);
        Assert.DoesNotContain("cccccccc", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GOV_AUTH_12_Authorized_Admin_Receives_Only_Approved_Metadata_Fields()
    {
        var actor = ActiveProjectSyntheticFixture.PlatformAdminWithMfa();
        var item = _metadata.CreateSafeRegistryItem(
            actor,
            SyntheticFixtureIds.ProjectId,
            nameof(ProjectLifecycleStatus.Active),
            "Colombo",
            DateTimeOffset.Parse("2026-11-25T12:00:00Z"));

        var json = JsonSerializer.Serialize(item);

        Assert.Contains(SyntheticFixtureIds.ProjectId.ToString(), json, StringComparison.Ordinal);
        Assert.Contains("Colombo", json, StringComparison.Ordinal);
        Assert.Contains("Active", json, StringComparison.Ordinal);
        AssertNoMarkerLeakage(json);
        Assert.Empty(_metadata.DetectPrivateFieldLeakage(typeof(AdminProjectRegistryItemDto)));
        Assert.Empty(_metadata.DetectPrivateFieldLeakage(typeof(AdminDashboardMetadataDto)));
        Assert.DoesNotContain("ContractValue", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Wage", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Vault", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Metadata_Serialization_Excludes_Planted_Private_Markers()
    {
        // Deliberately plant secrets in a parallel bag that must never appear on Admin DTOs.
        var planted = new Dictionary<string, string>
        {
            ["contractAmount"] = PrivateContractAmountMarker,
            ["bankReference"] = PrivateBankReferenceMarker,
            ["ownerContact"] = PrivateOwnerContactMarker,
            ["companyVault"] = PrivateCompanyVaultMarker,
            ["siteAddress"] = PrivateSiteAddressMarker
        };

        var dto = _metadata.CreateSafeDashboard(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            1,
            1,
            0,
            "7d");

        var adminJson = JsonSerializer.Serialize(dto);
        var plantedJson = JsonSerializer.Serialize(planted);

        Assert.Contains(PrivateContractAmountMarker, plantedJson, StringComparison.Ordinal);
        AssertNoMarkerLeakage(adminJson);
        Assert.True(_metadata.IsForbiddenCommercialField("contractSum"));
        Assert.True(_metadata.IsForbiddenCommercialField("bankSlip"));
        Assert.True(_metadata.IsForbiddenCommercialField("ownerEmail"));
        Assert.True(_metadata.IsForbiddenCommercialField("companyAiVault"));
        Assert.True(_metadata.IsForbiddenCommercialField("fullSiteAddress"));
    }

    private static void AssertNoMarkerLeakage(string json)
    {
        Assert.DoesNotContain(PrivateContractAmountMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(PrivateBankReferenceMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(PrivateOwnerContactMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(PrivateCompanyVaultMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(PrivateSiteAddressMarker, json, StringComparison.Ordinal);
    }
}
