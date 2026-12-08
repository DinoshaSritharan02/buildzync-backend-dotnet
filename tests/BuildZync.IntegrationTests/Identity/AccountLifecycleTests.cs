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
    public async Task DeleteAccount_BlocksWithActiveProject_AndAnonymizesWhenSafe()
    {
        var (db, service, hasher) = CreateHarness();
        await using var _ = db;
        var now = DateTimeOffset.UtcNow;

        var ownerWithActive = new User
        {
            Id = "usr_del_active",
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
            Id = "usr_del_safe",
            FullName = "Owner Free",
            Email = "owner.free@gmail.com",
            Phone = "+94774445566",
            Address = "Colombo",
            PasswordHash = hasher.HashPassword("Pass@1234"),
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-30)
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
        db.Users.AddRange(ownerWithActive, ownerCompletedOnly, admin);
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
            Id = "sess_del_safe",
            UserId = ownerCompletedOnly.Id,
            RefreshTokenHash = "h_del",
            FamilyId = "fam_del",
            CreatedAt = now.AddDays(-1),
            ExpiresAt = now.AddDays(7),
            FamilyExpiresAt = now.AddDays(30)
        });
        await db.SaveChangesAsync();

        var blocked = await service.DeleteAccountAsync(ownerWithActive.Id, "Pass@1234", null, false, now);
        Assert.False(blocked.Success);
        Assert.Equal(AccountLifecycleFailure.Conflict, blocked.Failure);

        var adminBlocked = await service.DeleteAccountAsync(admin.Id, "Pass@1234", null, false, now);
        Assert.False(adminBlocked.Success);
        Assert.Equal(AccountLifecycleFailure.Forbidden, adminBlocked.Failure);

        var wrongPw = await service.DeleteAccountAsync(ownerCompletedOnly.Id, "WrongPass", null, false, now);
        Assert.False(wrongPw.Success);

        var deletedOk = await service.DeleteAccountAsync(ownerCompletedOnly.Id, "Pass@1234", null, false, now);
        Assert.True(deletedOk.Success);

        var anonymized = await db.Users.SingleAsync(u => u.Id == ownerCompletedOnly.Id);
        Assert.Equal(AccountStates.Deactivated, anonymized.AccountState);
        Assert.Null(anonymized.PasswordHash);
        Assert.Equal("Deleted User", anonymized.FullName);
        Assert.StartsWith("deleted_", anonymized.Email);
        Assert.NotNull((await db.Set<AuthSession>().SingleAsync(s => s.Id == "sess_del_safe")).RevokedAt);
    }

    [Fact]
    public async Task PurgeInactiveAccounts_DeletesOnly180DayInactiveNonAdminWithoutActiveProjects()
    {
        var (db, service, hasher) = CreateHarness();
        await using var _ = db;
        var now = DateTimeOffset.UtcNow;

        var staleUser = new User
        {
            Id = "usr_stale_185d",
            FullName = "Inactive User",
            Email = "stale.user@gmail.com",
            Phone = "+94771110000",
            PasswordHash = hasher.HashPassword("Pass@1234"),
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-250),
            LastLoginAt = now.AddDays(-185)
        };
        var activeViaSession = new User
        {
            Id = "usr_recent_session",
            FullName = "Session Active",
            Email = "recent.sess@gmail.com",
            Phone = "+94771110001",
            PasswordHash = hasher.HashPassword("Pass@1234"),
            AccountCategory = AccountCategories.ProjectOwner,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-250),
            LastLoginAt = now.AddDays(-190)
        };
        var staleAdmin = new User
        {
            Id = "usr_stale_admin",
            FullName = "Stale Admin",
            Email = "admin.stale@buildzync.lk",
            Phone = "+94771110002",
            PasswordHash = hasher.HashPassword("Pass@1234"),
            AccountCategory = AccountCategories.PlatformAdmin,
            AccountState = AccountStates.Active,
            RegisteredAt = now.AddDays(-300),
            LastLoginAt = now.AddDays(-200)
        };
        db.Users.AddRange(staleUser, activeViaSession, staleAdmin);
        db.Set<AuthSession>().Add(new AuthSession
        {
            Id = "sess_recent_token",
            UserId = activeViaSession.Id,
            RefreshTokenHash = "h_rec",
            FamilyId = "fam_rec",
            CreatedAt = now.AddDays(-20),
            LastUsedAt = now.AddDays(-5),
            ExpiresAt = now.AddDays(10),
            FamilyExpiresAt = now.AddDays(30)
        });
        await db.SaveChangesAsync();

        var purge = await service.PurgeInactiveAccountsAsync(180, now);
        Assert.Equal(1, purge.DeletedCount);
        Assert.Equal(1, purge.SkippedAdminCount);

        Assert.Equal(AccountStates.Deactivated, (await db.Users.SingleAsync(u => u.Id == staleUser.Id)).AccountState);
        Assert.Equal(AccountStates.Active, (await db.Users.SingleAsync(u => u.Id == activeViaSession.Id)).AccountState);
        Assert.Equal(AccountStates.Active, (await db.Users.SingleAsync(u => u.Id == staleAdmin.Id)).AccountState);
    }
}
