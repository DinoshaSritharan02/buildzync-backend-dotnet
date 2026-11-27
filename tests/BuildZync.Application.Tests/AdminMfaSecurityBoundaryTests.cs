using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.Identity;
using BuildZync.Application.Identity.Admin;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Identity;
using DomainActor = BuildZync.Domain.Common.ActorContext;
using DomainRole = BuildZync.Domain.Common.ActorRole;

namespace BuildZync.Application.Tests;

/// <summary>
/// M7-01 Admin boundary checks against the existing M1 session and MFA rules.
/// No token is issued and no MFA channel is enabled.
/// </summary>
public class M7AdminSecurityBoundaryTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T09:00:00Z");
    private static readonly Guid AdminId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

    [Fact]
    public void Production_gates_stay_closed_and_a_matching_code_does_not_issue_a_session()
    {
        Assert.False(SessionProductionGate.IssuanceApproved);
        Assert.False(AdminProductionGate.MfaChannelApproved);
        Assert.False(AdminProductionGate.CredentialPolicyApproved);

        var signIn = AdminAuthenticationRules.Evaluate(new AdminCredentialCommand(
            AccountCategories.PlatformAdmin,
            AccountStates.Active,
            true,
            0,
            3,
            false));
        Assert.Equal(AdminSignInCode.MfaRequired, signIn.Code);
        Assert.False(signIn.SessionIssued);

        var code = "one-time-code";
        var challenge = new AuthChallenge
        {
            Id = "ch_1",
            UserId = "usr_admin",
            Purpose = MfaChallengeRules.Purpose,
            SecretHash = SecretDigest.Sha256Hex(code),
            ExpiresAt = Now.AddMinutes(5),
            CreatedAt = Now
        };
        var accepted = MfaChallengeRules.Verify(challenge, "usr_admin", code, 3, Now, false);
        Assert.False(accepted.SessionIssued);
        Assert.False(accepted.Audit.ContainsPresentedSecret);
        Assert.Equal("replay", MfaChallengeRules.Verify(challenge, "usr_admin", code, 3, Now, false).Reason);
        Assert.Equal(
            "expired",
            MfaChallengeRules.Verify(
                new AuthChallenge
                {
                    Id = "ch_old",
                    UserId = "usr_admin",
                    Purpose = MfaChallengeRules.Purpose,
                    SecretHash = challenge.SecretHash,
                    ExpiresAt = Now.AddMinutes(-1),
                    CreatedAt = Now.AddMinutes(-10)
                },
                "usr_admin",
                code,
                3,
                Now,
                false).Reason);
    }

    [Fact]
    public void Wrong_role_missing_mfa_suspension_and_stale_sessions_are_denied()
    {
        var owner = AdminAuthenticationRules.Evaluate(new AdminCredentialCommand(
            AccountCategories.ProjectOwner, AccountStates.Active, true, 0, 3, false));
        var contractor = AdminAuthenticationRules.Evaluate(new AdminCredentialCommand(
            AccountCategories.ContractorPm, AccountStates.Active, true, 0, 3, false));
        var suspended = AdminAuthenticationRules.Evaluate(new AdminCredentialCommand(
            AccountCategories.PlatformAdmin, AccountStates.Suspended, true, 0, 3, false));
        Assert.Equal(AdminSignInCode.NotAdmin, owner.Code);
        Assert.Equal(AdminSignInCode.NotAdmin, contractor.Code);
        Assert.Equal(AdminSignInCode.AccountBlocked, suspended.Code);
        Assert.False(owner.SessionIssued);

        var admin = new DomainActor(AdminId, DomainRole.PlatformAdmin, null, [], false);
        var missingMfa = GovernanceAuthorizationEvaluator.EvaluateGovernanceWrite(
            GovernancePrincipal.FromActor(admin));
        var suspendedActor = GovernanceAuthorizationEvaluator.EvaluateGovernanceWrite(
            GovernancePrincipal.FromActor(admin with { MfaVerified = true }, PlatformAccountStatus.Suspended));
        var revoked = GovernanceAuthorizationEvaluator.EvaluateGovernanceWrite(
            new GovernancePrincipal(admin with { MfaVerified = true }, SessionRevoked: true));
        var stale = GovernanceAuthorizationEvaluator.EvaluateGovernanceWrite(
            new GovernancePrincipal(admin with { MfaVerified = true }, PresentedTokenVersion: 1, CurrentTokenVersion: 2));
        var unauthenticated = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
            GovernancePrincipal.Unauthenticated());

        Assert.Equal(GovernanceAuthFailure.MfaRequired, missingMfa.Failure);
        Assert.Equal(GovernanceAuthFailure.ActorSuspended, suspendedActor.Failure);
        Assert.Equal(GovernanceAuthFailure.SessionInactive, revoked.Failure);
        Assert.Equal(GovernanceAuthFailure.SessionInactive, stale.Failure);
        Assert.Equal(GovernanceAuthFailure.Unauthenticated, unauthenticated.Failure);
    }

    [Fact]
    public void Admin_cannot_take_owner_contractor_or_client_supplied_authority()
    {
        var admin = new DomainActor(AdminId, DomainRole.PlatformAdmin, null, [], true);
        var principal = GovernancePrincipal.FromActor(admin);
        foreach (var role in new[] { DomainRole.ProjectOwner, DomainRole.ContractorPm, DomainRole.SiteSupervisor })
        {
            var denied = GovernanceAuthorizationEvaluator.EvaluateBusinessImpersonation(principal, role);
            Assert.Equal(GovernanceAuthFailure.BusinessActionDenied, denied.Failure);
        }

        var hook = new DenyByDefaultPermissionHook();
        var clientRole = hook.Evaluate(
            new ActorContext
            {
                UserId = "usr_admin",
                Role = ActorRole.PlatformAdmin,
                MfaVerified = true
            },
            new PermissionRequest(null, null, "ProjectOwner"));
        Assert.False(clientRole.Allowed);
        Assert.Contains("client-supplied", clientRole.Reason, StringComparison.OrdinalIgnoreCase);
    }
}
