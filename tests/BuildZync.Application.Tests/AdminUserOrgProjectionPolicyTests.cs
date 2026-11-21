using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Tests;

/// <summary>M7-03 — user/org directory projections without commercial leakage.</summary>
public class AdminUserOrgProjectionPolicyTests
{
    private readonly AdminUserOrgProjectionPolicy _policy = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-20T04:00:00Z");

    [Fact]
    public void Projects_User_And_Org_Without_Private_Fields()
    {
        var user = new PlatformUserAccount(
            SyntheticFixtureIds.ContractorPmUserId,
            ActorRole.ContractorPm,
            PlatformAccountStatus.Suspended,
            SyntheticFixtureIds.OrganisationId,
            CompanyVerificationStatus.Verified,
            RowVersion: 2,
            Now.AddDays(-1),
            Now,
            "Policy breach",
            null);

        var userDto = _policy.ProjectUser(ActiveProjectSyntheticFixture.PlatformAdminWithMfa(), user);
        Assert.Equal(nameof(PlatformAccountStatus.Suspended), userDto.AccountStatus);
        Assert.Equal(nameof(CompanyVerificationStatus.Verified), userDto.CompanyVerificationStatus);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminUserDirectoryItemDto)));

        var org = new PlatformOrganisationAccount(
            SyntheticFixtureIds.OrganisationId,
            "Synthetic Org",
            OrganisationAccountStatus.Active,
            CompanyVerificationStatus.Verified,
            1,
            Now,
            null,
            null,
            null);

        var orgDto = _policy.ProjectOrganisation(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(), org);
        Assert.Equal("Synthetic Org", orgDto.DisplayName);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminOrganisationDirectoryItemDto)));
    }

    [Fact]
    public void Non_Admin_Cannot_Project_Directory()
    {
        var user = new PlatformUserAccount(
            Guid.NewGuid(), ActorRole.ProjectOwner, PlatformAccountStatus.Active,
            null, null, 1, Now, null, null, null);

        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectUser(ActiveProjectSyntheticFixture.ContractorPm(), user));
    }
}
