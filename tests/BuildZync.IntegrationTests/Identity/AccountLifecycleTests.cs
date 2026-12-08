using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Shared")]
public sealed class AccountLifecycleTests
{
    private static (BuildZyncDbContext Db, AccountLifecycleService Service, Pbkdf2ContractorPasswordHasher Hasher) CreateHarness(
        string? name = null)
    {
        var dbName = name ?? $"bz_lifecycle_{Guid.NewGuid():N}";
        var db = new BuildZyncDbContext(
            new DbContextOptionsBuilder<BuildZyncDbContext>().UseInMemoryDatabase(dbName).Options);
        var hasher = new Pbkdf2ContractorPasswordHasher();
        var service = new AccountLifecycleService(
            db,
            hasher,
            NullLogger<AccountLifecycleService>.Instance);

        return (db, service, hasher);
    }

    [Fact]
    public async Task ChangePassword_VerifiesCurrentAndRevokesOtherSessionsOnly()
    {
        var (db, service, hasher) = CreateHarness();
        await using var _ = db;
        var now = DateTimeOffset.UtcNow;

        var user = new User
        {
            Id = "usr_pw_chg_1",
            FullName = "Kasun Fernando",
            Email = "kasun.fernando@gmail.com",
            Phone = "+94772223344",
            PasswordHash = hasher.HashPassword("OldPass@123"),
            AccountCategory = AccountCategories.ContractorPm,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-15)
        };
        db.Users.Add(user);
        db.Set<AuthSession>().AddRange(
            new AuthSession
            {
                Id = "sess_current",
                UserId = user.Id,
                RefreshTokenHash = "h1",
                FamilyId = "fam_current",
                CreatedAt = now.AddHours(-1),
                ExpiresAt = now.AddDays(7),
                FamilyExpiresAt = now.AddDays(30)
            },
            new AuthSession
            {
                Id = "sess_other",
                UserId = user.Id,
                RefreshTokenHash = "h2",
                FamilyId = "fam_other",
                CreatedAt = now.AddDays(-2),
                ExpiresAt = now.AddDays(7),
                FamilyExpiresAt = now.AddDays(30)
            });
        await db.SaveChangesAsync();

        var wrongCurrent = await service.ChangePasswordAsync(user.Id, "Wrong@123", "NewPass@999", "fam_current", now);
        Assert.False(wrongCurrent.Success);

        var samePw = await service.ChangePasswordAsync(user.Id, "OldPass@123", "OldPass@123", "fam_current", now);
        Assert.False(samePw.Success);

        var ok = await service.ChangePasswordAsync(user.Id, "OldPass@123", "NewPass@999", "fam_current", now);
        Assert.True(ok.Success);

        var updated = await db.Users.SingleAsync(u => u.Id == user.Id);
        Assert.True(hasher.VerifyPassword("NewPass@999", updated.PasswordHash!));
        Assert.Null((await db.Set<AuthSession>().SingleAsync(s => s.Id == "sess_current")).RevokedAt);
        Assert.NotNull((await db.Set<AuthSession>().SingleAsync(s => s.Id == "sess_other")).RevokedAt);
    }

    [Fact]
    public async Task DeactivateAccount_BlocksWithActiveProject_AndRevokesSessionsWhenSafe()
    {
        var (db, service, hasher) = CreateHarness();
        await using var _ = db;
        var now = DateTimeOffset.UtcNow;

        var ownerWithActive = new User
        {
            Id = "usr_deact_active",
            FullName = "Owner Busy",
            Email = "owner.busy@gmail.com",
            Phone = "+94771112233",
            PasswordHash = hasher.HashPassword("Pass@1234"),
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-30)
        };
        var ownerCompletedOnly = new User
        {
            Id = "usr_deact_safe",
            FullName = "Owner Free",
            Email = "owner.free@gmail.com",
            Phone = "+94774445566",
            Address = "Colombo",
            PasswordHash = hasher.HashPassword("Pass@1234"),
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-30)
        };
        var googleOnlyOwner = new User
        {
            Id = "usr_deact_google",
            FullName = "Google Owner",
            Email = "owner.google@gmail.com",
            Phone = "+94775556677",
            PasswordHash = null,
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-10)
        };
        var admin = new User
        {
            Id = "usr_admin",
            FullName = "Admin User",
            Email = "admin@buildzync.lk",
            Phone = "+94770000001",
            PasswordHash = hasher.HashPassword("Pass@1234"),
            AccountCategory = AccountCategories.PlatformAdmin,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-90)
        };
        db.Users.AddRange(ownerWithActive, ownerCompletedOnly, googleOnlyOwner, admin);
        db.Projects.AddRange(
            new Project
            {
                Id = "proj_active_1",
                OwnerUserId = ownerWithActive.Id,
                Title = "Villa Build",
                ProjectCode = "PRJ-001",
                ProjectType = "Residential",
                Location = "Kandy",
                District = "Kandy",
                Status = "InProgress",
                CreatedAt = now.AddDays(-20),
                UpdatedAt = now
            },
            new Project
            {
                Id = "proj_done_1",
                OwnerUserId = ownerCompletedOnly.Id,
                Title = "Old Build",
                ProjectCode = "PRJ-002",
                ProjectType = "Residential",
                Location = "Galle",
                District = "Galle",
                Status = "COMPLETED",
                CreatedAt = now.AddDays(-200),
                UpdatedAt = now.AddDays(-10)
            });
        db.Set<AuthSession>().Add(new AuthSession
        {
            Id = "sess_deact_safe",
            UserId = ownerCompletedOnly.Id,
            RefreshTokenHash = "h_deact",
            FamilyId = "fam_deact",
            CreatedAt = now.AddDays(-1),
            ExpiresAt = now.AddDays(7),
            FamilyExpiresAt = now.AddDays(30)
        });
        await db.SaveChangesAsync();

        var blocked = await service.DeactivateAccountAsync(ownerWithActive.Id, "Pass@1234", null, now);
        Assert.False(blocked.Success);
        Assert.Equal(AccountLifecycleFailure.Conflict, blocked.Failure);

        var adminBlocked = await service.DeactivateAccountAsync(admin.Id, "Pass@1234", null, now);
        Assert.False(adminBlocked.Success);
        Assert.Equal(AccountLifecycleFailure.Forbidden, adminBlocked.Failure);

        var wrongPw = await service.DeactivateAccountAsync(ownerCompletedOnly.Id, "WrongPass", null, now);
        Assert.False(wrongPw.Success);

        var deactivatedOk = await service.DeactivateAccountAsync(ownerCompletedOnly.Id, "Pass@1234", null, now);
        Assert.True(deactivatedOk.Success);

        var deactivatedUser = await db.Users.SingleAsync(u => u.Id == ownerCompletedOnly.Id);
        Assert.Equal(AccountStates.Deactivated, deactivatedUser.AccountState);
        Assert.Equal("Owner Free", deactivatedUser.FullName);
        Assert.Equal("owner.free@gmail.com", deactivatedUser.Email);
        Assert.NotNull((await db.Set<AuthSession>().SingleAsync(s => s.Id == "sess_deact_safe")).RevokedAt);

        var wrongConfirm = await service.DeactivateAccountAsync(googleOnlyOwner.Id, null, "DELETE", now);
        Assert.False(wrongConfirm.Success);

        var googleDeactivatedOk = await service.DeactivateAccountAsync(googleOnlyOwner.Id, null, "DEACTIVATE", now);
        Assert.True(googleDeactivatedOk.Success);
        Assert.Equal(AccountStates.Deactivated, (await db.Users.SingleAsync(u => u.Id == googleOnlyOwner.Id)).AccountState);
    }
}
