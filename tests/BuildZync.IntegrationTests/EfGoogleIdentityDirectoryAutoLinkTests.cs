using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.IntegrationTests;

public class EfGoogleIdentityDirectoryAutoLinkTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private static BuildZyncDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseInMemoryDatabase("GoogleAutoLinkTests_" + Guid.NewGuid().ToString("N"))
            .Options;
        return new BuildZyncDbContext(options);
    }

    [Fact]
    public void Active_contractor_password_account_auto_links_and_reuses_link_on_subsequent_login()
    {
        using var db = CreateInMemoryDb();
        db.Users.Add(new User
        {
            Id = "usr_pm_autolink_1",
            FullName = "Test Contractor PM",
            Email = "contractor.pm@example.com",
            Phone = "+94771112222",
            PasswordHash = "hashed-pw",
            AccountCategory = AccountCategories.ContractorPm,
            AccountState = AccountStates.Active,
            RegisteredAt = Now.AddDays(-1)
        });
        db.SaveChanges();

        var directory = new EfGoogleIdentityDirectory(db);

        var firstLink = directory.TryLinkVerifiedEmailAccount(
            "CONTRACTOR.PM@example.com",
            GoogleOidcIssuers.Accounts,
            "google-sub-pm-1",
            GoogleClientPlatforms.AngularContractor,
            Now);

        Assert.NotNull(firstLink);
        Assert.Equal("usr_pm_autolink_1", firstLink.UserId);
        Assert.Equal(AccountCategories.ContractorPm, firstLink.AccountCategory);

        var persisted = Assert.Single(db.Set<UserExternalIdentity>());
        Assert.Equal("google", persisted.ProviderCode);
        Assert.Equal("VerifiedEmailAutoLink", persisted.LinkMethod);
        Assert.Equal("Active", persisted.LinkStatus);
        Assert.True(persisted.EmailVerifiedAtLink);

        var secondLookup = directory.FindByIssuerAndSubject(GoogleOidcIssuers.Accounts, "google-sub-pm-1");
        Assert.NotNull(secondLookup);
        Assert.Equal("usr_pm_autolink_1", secondLookup.UserId);
    }

    [Theory]
    [InlineData(AccountCategories.PlatformAdmin, AccountStates.Active, GoogleClientPlatforms.AngularContractor)]
    [InlineData(AccountCategories.SiteSupervisor, AccountStates.Active, GoogleClientPlatforms.AngularContractor)]
    [InlineData(AccountCategories.ProjectOwner, AccountStates.Active, GoogleClientPlatforms.AngularContractor)]
    [InlineData(AccountCategories.ContractorPm, AccountStates.Suspended, GoogleClientPlatforms.AngularContractor)]
    [InlineData(AccountCategories.ContractorPm, AccountStates.Active, GoogleClientPlatforms.FlutterOwner)]
    public void Ineligible_roles_states_or_cross_platform_accounts_are_never_auto_linked(
        string accountCategory,
        string accountState,
        string clientPlatform)
    {
        using var db = CreateInMemoryDb();
        db.Users.Add(new User
        {
            Id = "usr_blocked_1",
            FullName = "Blocked Account",
            Email = "blocked@example.com",
            Phone = "+94771113333",
            PasswordHash = "hashed-pw",
            AccountCategory = accountCategory,
            AccountState = accountState,
            RegisteredAt = Now.AddDays(-1)
        });
        db.SaveChanges();

        var directory = new EfGoogleIdentityDirectory(db);

        var linked = directory.TryLinkVerifiedEmailAccount(
            "blocked@example.com",
            GoogleOidcIssuers.Accounts,
            "google-sub-blocked-1",
            clientPlatform,
            Now);

        Assert.Null(linked);
        Assert.Empty(db.Set<UserExternalIdentity>());
    }
}
