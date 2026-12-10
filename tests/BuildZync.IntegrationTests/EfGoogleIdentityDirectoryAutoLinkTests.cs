using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Onboarding;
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

    [Fact]
    public void Pending_owner_email_password_account_auto_activates_and_links_on_verified_google_login()
    {
        using var db = CreateInMemoryDb();
        db.Users.Add(new User
        {
            Id = "usr_owner_pending_1",
            FullName = "Pending Owner",
            Email = "owner.pending@gmail.com",
            Phone = "+94771114444",
            PasswordHash = "hashed-pw",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Pending,
            RegisteredAt = Now.AddMinutes(-5)
        });
        db.SaveChanges();

        var directory = new EfGoogleIdentityDirectory(db);

        var linked = directory.TryLinkVerifiedEmailAccount(
            "owner.pending@gmail.com",
            GoogleOidcIssuers.Accounts,
            "google-sub-owner-pending-1",
            GoogleClientPlatforms.FlutterOwner,
            Now);

        Assert.NotNull(linked);
        Assert.Equal("usr_owner_pending_1", linked.UserId);
        Assert.Equal(AccountStates.Active, linked.AccountState);

        var reloaded = db.Users.Single(u => u.Id == "usr_owner_pending_1");
        Assert.Equal(AccountStates.Active, reloaded.AccountState);
    }

    [Fact]
    public async Task Google_onboarding_with_optional_password_enables_subsequent_email_password_login()
    {
        using var db = CreateInMemoryDb();
        var user = new User
        {
            Id = "usr_google_pw_1",
            FullName = "Google Owner",
            Email = "google.owner@gmail.com",
            Phone = "+94771115555",
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Pending,
            RegisteredAt = Now
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var hasher = new Pbkdf2ContractorPasswordHasher();
        var onboardingDirectory = new EfGoogleOnboardingDirectory(db);
        var passwordHash = hasher.HashPassword("StrongPass123!");

        await onboardingDirectory.ActivateOnboardedUserAsync(
            user.Id,
            "Colombo",
            "en",
            Now,
            CancellationToken.None,
            passwordHash);

        var workspace = new EfContractorRegistrationWorkspace(db);
        var otpSink = new CapturingOtpSink();
        var regService = new ContractorRegistrationService(workspace, hasher, otpSink);

        var signIn = await regService.VerifyCredentialsAsync("google.owner@gmail.com", "StrongPass123!", Now.AddMinutes(1));
        Assert.True(signIn.Success);
        Assert.Equal(user.Id, signIn.User!.Id);
    }

    [Fact]
    public async Task Google_only_account_without_password_gives_guidance_and_can_set_password_via_recovery()
    {
        using var db = CreateInMemoryDb();
        db.Users.Add(new User
        {
            Id = "usr_google_only_1",
            FullName = "Google Only User",
            Email = "google.only@gmail.com",
            Phone = "+94771116666",
            PasswordHash = null,
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = Now.AddDays(-2)
        });
        await db.SaveChangesAsync();

        var hasher = new Pbkdf2ContractorPasswordHasher();
        var workspace = new EfContractorRegistrationWorkspace(db);
        var otpSink = new CapturingOtpSink();
        var regService = new ContractorRegistrationService(workspace, hasher, otpSink);

        var failedSignIn = await regService.VerifyCredentialsAsync("google.only@gmail.com", "AnyPass123!", Now);
        Assert.False(failedSignIn.Success);
        Assert.Contains("Forgot Password", failedSignIn.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var started = await regService.StartPasswordRecoveryAsync("google.only@gmail.com", Now);
        Assert.True(started);
        Assert.False(string.IsNullOrWhiteSpace(otpSink.LastCode));

        var completed = await regService.CompletePasswordRecoveryAsync(
            "google.only@gmail.com",
            otpSink.LastCode!,
            "NewSecurePass123!",
            Now.AddMinutes(1));
        Assert.True(completed.Success);

        var signInAfterRecovery = await regService.VerifyCredentialsAsync(
            "google.only@gmail.com",
            "NewSecurePass123!",
            Now.AddMinutes(2));
        Assert.True(signInAfterRecovery.Success);
        Assert.Equal("usr_google_only_1", signInAfterRecovery.User!.Id);
    }

    private sealed class CapturingOtpSink : IOtpNotificationSink
    {
        public string? LastCode { get; private set; }

        public Task DeliverRegistrationOtpAsync(
            string email,
            string fullName,
            string code,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            LastCode = code;
            return Task.CompletedTask;
        }
    }
}
