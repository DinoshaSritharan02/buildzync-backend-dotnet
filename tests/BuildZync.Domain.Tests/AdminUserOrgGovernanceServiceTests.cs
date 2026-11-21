using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M7-03 — user/org suspend/reactivate + scoped platform role policies.
/// Acceptance: unauthorized admin, suspended staff, invalid target.
/// </summary>
public class AdminUserOrgGovernanceServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-20T04:00:00Z");
    private static readonly Guid AdminId = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    [Fact]
    public void Suspend_And_Reactivate_User_Preserves_Verification_And_Audits()
    {
        var target = ActivePm(CompanyVerificationStatus.Verified);

        var suspended = AdminUserOrgGovernanceService.SuspendUser(
            Admin(), target, "Policy ADM-UC-009 breach", Now, expectedRowVersion: 1).Value!;

        Assert.Equal(PlatformAccountStatus.Suspended, suspended.Account.AccountStatus);
        Assert.Equal(CompanyVerificationStatus.Verified, suspended.Account.CompanyVerificationStatus);
        Assert.True(suspended.SessionsRevoked);
        Assert.Equal("ACCOUNT_SUSPEND", suspended.AuditEvent.Action);
        Assert.Contains("Verified", suspended.AuditEvent.Summary, StringComparison.Ordinal);

        var reactivated = AdminUserOrgGovernanceService.ReactivateUser(
            Admin(),
            suspended.Account,
            "Appeal accepted — access restored",
            Now.AddHours(1),
            expectedRowVersion: 2).Value!;

        Assert.Equal(PlatformAccountStatus.Active, reactivated.Account.AccountStatus);
        Assert.Equal(CompanyVerificationStatus.Verified, reactivated.Account.CompanyVerificationStatus);
        Assert.Equal("ACCOUNT_REACTIVATE", reactivated.AuditEvent.Action);
        Assert.False(reactivated.SessionsRevoked);
    }

    [Fact]
    public void Unauthorized_Admin_And_Non_Admin_Writes_Are_Denied()
    {
        var target = ActivePm();

        var pm = AdminUserOrgGovernanceService.SuspendUser(
            Pm(), target, "nope", Now, expectedRowVersion: 1);
        Assert.Equal(AdminGovernanceErrorCode.UnauthorizedWrite, pm.Error!.Code);

        var noMfa = AdminUserOrgGovernanceService.SuspendUser(
            Admin() with { MfaVerified = false }, target, "nope", Now, expectedRowVersion: 1);
        Assert.Equal(AdminGovernanceErrorCode.MfaRequired, noMfa.Error!.Code);
    }

    [Fact]
    public void Suspended_Admin_Staff_Cannot_Govern()
    {
        var target = ActivePm();

        var result = AdminUserOrgGovernanceService.SuspendUser(
            Admin(),
            target,
            "reason",
            Now,
            expectedRowVersion: 1,
            actorAccountStatus: PlatformAccountStatus.Suspended);

        Assert.Equal(AdminGovernanceErrorCode.ActorSuspended, result.Error!.Code);
    }

    [Fact]
    public void Suspended_Operational_Staff_Are_Denied_By_Scope_Policy()
    {
        var denied = PlatformRoleScopePolicy.EnsureNotSuspendedForOperations(
            Pm(), PlatformAccountStatus.Suspended);

        Assert.Equal(AdminGovernanceErrorCode.ActorSuspended, denied.Error!.Code);

        var ok = PlatformRoleScopePolicy.EnsureNotSuspendedForOperations(
            Pm(), PlatformAccountStatus.Active);
        Assert.True(ok.IsSuccess);
    }

    [Fact]
    public void Invalid_Targets_Are_Rejected()
    {
        var alreadySuspended = ActivePm() with { AccountStatus = PlatformAccountStatus.Suspended };
        var suspendAgain = AdminUserOrgGovernanceService.SuspendUser(
            Admin(), alreadySuspended, "again", Now, expectedRowVersion: 1);
        Assert.Equal(AdminGovernanceErrorCode.InvalidTarget, suspendAgain.Error!.Code);

        var active = ActivePm();
        var reactivateActive = AdminUserOrgGovernanceService.ReactivateUser(
            Admin(), active, "n/a", Now, expectedRowVersion: 1);
        Assert.Equal(AdminGovernanceErrorCode.InvalidTarget, reactivateActive.Error!.Code);

        var self = ActivePm() with { UserId = AdminId, PlatformRole = ActorRole.PlatformAdmin };
        var selfSuspend = AdminUserOrgGovernanceService.SuspendUser(
            Admin(), self, "self", Now, expectedRowVersion: 1);
        Assert.Equal(AdminGovernanceErrorCode.SelfRestrictionDenied, selfSuspend.Error!.Code);

        var noReason = AdminUserOrgGovernanceService.SuspendUser(
            Admin(), ActivePm(), "  ", Now, expectedRowVersion: 1);
        Assert.Equal(AdminGovernanceErrorCode.ReasonRequired, noReason.Error!.Code);
    }

    [Fact]
    public void Organisation_Suspend_Reactivate_Keeps_Verification_Separate()
    {
        var org = new PlatformOrganisationAccount(
            OrgId,
            "Colombo Builders",
            OrganisationAccountStatus.Active,
            CompanyVerificationStatus.Verified,
            RowVersion: 1,
            Now,
            null,
            null,
            null);

        var suspended = AdminUserOrgGovernanceService.SuspendOrganisation(
            Admin(), org, "Licence expired", Now, expectedRowVersion: 1).Value!;

        Assert.Equal(OrganisationAccountStatus.Suspended, suspended.Organisation.AccountStatus);
        Assert.Equal(CompanyVerificationStatus.Verified, suspended.Organisation.VerificationStatus);
        Assert.True(suspended.SessionsRevoked);

        var reactivated = AdminUserOrgGovernanceService.ReactivateOrganisation(
            Admin(),
            suspended.Organisation,
            "Licence renewed",
            Now.AddDays(1),
            expectedRowVersion: 2).Value!;

        Assert.Equal(OrganisationAccountStatus.Active, reactivated.Organisation.AccountStatus);
        Assert.Equal(CompanyVerificationStatus.Verified, reactivated.Organisation.VerificationStatus);
    }

    [Fact]
    public void Verification_Approval_Does_Not_Silently_Reactivate_Suspended_Account()
    {
        var suspended = ActivePm(CompanyVerificationStatus.Rejected) with
        {
            AccountStatus = PlatformAccountStatus.Suspended,
            SuspensionReason = "Fraud review"
        };

        var afterVerify = AdminUserOrgGovernanceService
            .ApplyVerificationDecisionWithoutReactivation(
                suspended,
                CompanyVerificationStatus.Verified).Value!;

        Assert.Equal(PlatformAccountStatus.Suspended, afterVerify.AccountStatus);
        Assert.Equal(CompanyVerificationStatus.Verified, afterVerify.CompanyVerificationStatus);
        Assert.Equal("Fraud review", afterVerify.SuspensionReason);
    }

    [Fact]
    public void Stale_RowVersion_Is_Rejected()
    {
        var stale = AdminUserOrgGovernanceService.SuspendUser(
            Admin(), ActivePm(), "reason", Now, expectedRowVersion: 99);

        Assert.Equal(AdminGovernanceErrorCode.StaleVersion, stale.Error!.Code);
    }

    private static PlatformUserAccount ActivePm(
        CompanyVerificationStatus? verification = CompanyVerificationStatus.PendingReview) =>
        new(
            PmId,
            ActorRole.ContractorPm,
            PlatformAccountStatus.Active,
            OrgId,
            verification,
            RowVersion: 1,
            Now.AddDays(-10),
            null,
            null,
            null);

    private static ActorContext Admin() =>
        new(AdminId, ActorRole.PlatformAdmin, null, [], MfaVerified: true);

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa")], false);
}
