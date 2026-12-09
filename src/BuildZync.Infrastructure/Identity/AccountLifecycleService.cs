using BuildZync.Application.Identity.Onboarding;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Identity;

public enum AccountLifecycleFailure
{
    None,
    InvalidInput,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict
}

public sealed record AccountLifecycleResult(
    bool Success,
    AccountLifecycleFailure Failure = AccountLifecycleFailure.None,
    string? ErrorMessage = null)
{
    public static AccountLifecycleResult Ok() => new(true);

    public static AccountLifecycleResult Fail(AccountLifecycleFailure failure, string errorMessage) =>
        new(false, failure, errorMessage);
}

public sealed record AccountPurgeResult(int DeletedCount, int SkippedActiveProjectCount, int SkippedAdminCount);

/// <summary>
/// Manages authenticated user self-service account security and lifecycle operations:
/// password updates, safe account deactivation, safe account deletion (anonymize + revoke),
/// and 180-day inactive account cleanup.
/// </summary>
public sealed class AccountLifecycleService(
    BuildZyncDbContext dbContext,
    IContractorPasswordHasher passwordHasher,
    ILogger<AccountLifecycleService> logger)
{
    public const int DefaultInactiveDeleteDays = 180;
    private static readonly HashSet<string> ActiveProjectStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ACTIVE",
        "INPROGRESS",
        "IN_PROGRESS",
        "EXECUTION",
        "AWARDED",
        "HANDOVER",
        "ONGOING"
    };

    public async Task<AccountLifecycleResult> ChangePasswordAsync(
        string userId,
        string? currentPassword,
        string newPassword,
        string? currentSessionFamilyId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
            .ConfigureAwait(false);

        if (user is null || !string.Equals(user.AccountState, AccountStates.Active, StringComparison.Ordinal))
        {
            return AccountLifecycleResult.Fail(AccountLifecycleFailure.Unauthorized, "Canonical account could not be resolved.");
        }

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8 || newPassword.Length > 128)
        {
            return AccountLifecycleResult.Fail(
                AccountLifecycleFailure.InvalidInput,
                "New password must be between 8 and 128 characters.");
        }

        if (!string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            if (string.IsNullOrEmpty(currentPassword) || !passwordHasher.VerifyPassword(currentPassword, user.PasswordHash))
            {
                return AccountLifecycleResult.Fail(AccountLifecycleFailure.InvalidInput, "Current password is incorrect.");
            }

            if (passwordHasher.VerifyPassword(newPassword, user.PasswordHash))
            {
                return AccountLifecycleResult.Fail(
                    AccountLifecycleFailure.InvalidInput,
                    "New password must be different from your current password.");
            }
        }

        user.PasswordHash = passwordHasher.HashPassword(newPassword);
        user.MustChangePassword = false;

        // Revoke other active sessions so old devices must sign in again while preserving the active session.
        var otherSessions = await dbContext.Set<AuthSession>()
            .Where(s => s.UserId == user.Id && s.RevokedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var session in otherSessions)
        {
            if (string.IsNullOrWhiteSpace(currentSessionFamilyId)
                || !string.Equals(session.FamilyId, currentSessionFamilyId, StringComparison.Ordinal))
            {
                session.RevokedAt = now;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Changed password for user {UserId}.", user.Id);
        return AccountLifecycleResult.Ok();
    }

    public async Task<AccountLifecycleResult> DeleteAccountAsync(
        string userId,
        string? currentPassword,
        string? confirmationText,
        bool isSystemAutoDelete,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            return AccountLifecycleResult.Fail(AccountLifecycleFailure.NotFound, "Account not found.");
        }

        if (string.Equals(user.AccountState, AccountStates.Deactivated, StringComparison.Ordinal))
        {
            return AccountLifecycleResult.Fail(AccountLifecycleFailure.InvalidInput, "Account is already deleted.");
        }

        if (string.Equals(user.AccountCategory, AccountCategories.PlatformAdmin, StringComparison.Ordinal))
        {
            return AccountLifecycleResult.Fail(
                AccountLifecycleFailure.Forbidden,
                "Platform administrator accounts cannot be deleted through self-service.");
        }

        if (!isSystemAutoDelete)
        {
            if (!string.IsNullOrWhiteSpace(user.PasswordHash))
            {
                if (string.IsNullOrEmpty(currentPassword) || !passwordHasher.VerifyPassword(currentPassword, user.PasswordHash))
                {
                    return AccountLifecycleResult.Fail(
                        AccountLifecycleFailure.InvalidInput,
                        "Enter your current password to confirm permanent account deletion.");
                }
            }
            else if (!string.Equals(confirmationText?.Trim(), "DELETE", StringComparison.OrdinalIgnoreCase))
            {
                return AccountLifecycleResult.Fail(
                    AccountLifecycleFailure.InvalidInput,
                    "Type DELETE to confirm permanent account deletion.");
            }
        }

        if (await HasBlockingActiveProjectAsync(user, cancellationToken).ConfigureAwait(false))
        {
            return AccountLifecycleResult.Fail(
                AccountLifecycleFailure.Conflict,
                "You have an active project in progress. Complete or hand over the project before deleting your account.");
        }

        // Safe Anonymize + Deactivate: frees the original Gmail for re-registration, revokes all sessions/links,
        // and preserves referential integrity on historical projects/agreements/claims.
        user.AccountState = AccountStates.Deactivated;
        user.PasswordHash = null;
        user.Email = $"deleted_{user.Id}@deleted.buildzync.local";
        user.FullName = "Deleted User";
        user.Phone = string.Empty;
        user.Address = null;
        user.NicNumber = null;
        user.AvatarUrl = null;
        user.MfaEnabled = false;
        user.TokenVersion++;

        var sessions = await dbContext.Set<AuthSession>()
            .Where(s => s.UserId == user.Id && s.RevokedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var session in sessions)
        {
            session.RevokedAt = now;
        }

        var externalLinks = await dbContext.Set<UserExternalIdentity>()
            .Where(x => x.UserId == user.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (externalLinks.Count > 0)
        {
            dbContext.Set<UserExternalIdentity>().RemoveRange(externalLinks);
        }

        var unconsumedChallenges = await dbContext.Set<AuthChallenge>()
            .Where(c => c.UserId == user.Id && c.ConsumedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var challenge in unconsumedChallenges)
        {
            challenge.ConsumedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation(
            "Deactivated and anonymized account {UserId} (AutoInactivePurge={Auto}).",
            user.Id,
            isSystemAutoDelete);

        return AccountLifecycleResult.Ok();
    }

    public async Task<AccountLifecycleResult> DeactivateAccountAsync(
        string userId,
        string? currentPassword,
        string? confirmationText,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var user = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            return AccountLifecycleResult.Fail(AccountLifecycleFailure.NotFound, "Account not found.");
        }

        if (string.Equals(user.AccountState, AccountStates.Deactivated, StringComparison.Ordinal))
        {
            return AccountLifecycleResult.Fail(AccountLifecycleFailure.InvalidInput, "Account is already deactivated.");
        }

        if (string.Equals(user.AccountCategory, AccountCategories.PlatformAdmin, StringComparison.Ordinal))
        {
            return AccountLifecycleResult.Fail(
                AccountLifecycleFailure.Forbidden,
                "Platform administrator accounts cannot be deactivated through self-service.");
        }

        if (!string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            if (string.IsNullOrEmpty(currentPassword) || !passwordHasher.VerifyPassword(currentPassword, user.PasswordHash))
            {
                return AccountLifecycleResult.Fail(
                    AccountLifecycleFailure.InvalidInput,
                    "Enter your current password to confirm account deactivation.");
            }
        }
        else if (!string.Equals(confirmationText?.Trim(), "DEACTIVATE", StringComparison.OrdinalIgnoreCase))
        {
            return AccountLifecycleResult.Fail(
                AccountLifecycleFailure.InvalidInput,
                "Type DEACTIVATE to confirm account deactivation.");
        }

        if (await HasBlockingActiveProjectAsync(user, cancellationToken).ConfigureAwait(false))
        {
            return AccountLifecycleResult.Fail(
                AccountLifecycleFailure.Conflict,
                "You have an active project in progress. Complete or hand over the project before deactivating your account.");
        }

        // Deactivate account: revokes all active sessions/challenges and blocks sign-in
        // while preserving historical project, agreement, and identity records.
        user.AccountState = AccountStates.Deactivated;
        user.TokenVersion++;

        var sessions = await dbContext.Set<AuthSession>()
            .Where(s => s.UserId == user.Id && s.RevokedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var session in sessions)
        {
            session.RevokedAt = now;
        }

        var unconsumedChallenges = await dbContext.Set<AuthChallenge>()
            .Where(c => c.UserId == user.Id && c.ConsumedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var challenge in unconsumedChallenges)
        {
            challenge.ConsumedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Deactivated account {UserId}.", user.Id);

        return AccountLifecycleResult.Ok();
    }

    public async Task<AccountPurgeResult> PurgeInactiveAccountsAsync(
        int inactiveDays,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var safeDays = Math.Max(1, inactiveDays);
        var cutoff = now.AddDays(-safeDays);

        var candidates = await dbContext.Users
            .Where(u => u.AccountState != AccountStates.Deactivated)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var deleted = 0;
        var skippedActive = 0;
        var skippedAdmin = 0;

        foreach (var user in candidates)
        {
            if (string.Equals(user.AccountCategory, AccountCategories.PlatformAdmin, StringComparison.Ordinal))
            {
                skippedAdmin++;
                continue;
            }

            var lastLoginOrReg = user.LastLoginAt ?? user.RegisteredAt;
            if (lastLoginOrReg > cutoff)
            {
                continue;
            }

            var userSessions = await dbContext.Set<AuthSession>()
                .AsNoTracking()
                .Where(s => s.UserId == user.Id)
                .Select(s => s.LastUsedAt ?? s.CreatedAt)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var latestSessionActivity = userSessions.Count > 0 ? userSessions.Max() : (DateTimeOffset?)null;
            var effectiveLastActive = latestSessionActivity.HasValue && latestSessionActivity.Value > lastLoginOrReg
                ? latestSessionActivity.Value
                : lastLoginOrReg;

            if (effectiveLastActive > cutoff)
            {
                continue;
            }

            var res = await DeleteAccountAsync(
                user.Id,
                currentPassword: null,
                confirmationText: null,
                isSystemAutoDelete: true,
                now,
                cancellationToken).ConfigureAwait(false);

            if (res.Success)
            {
                deleted++;
            }
            else if (res.Failure == AccountLifecycleFailure.Conflict)
            {
                skippedActive++;
            }
        }

        return new AccountPurgeResult(deleted, skippedActive, skippedAdmin);
    }
    private async Task<bool> HasBlockingActiveProjectAsync(User user, CancellationToken cancellationToken)
    {
        var ownedProjects = await dbContext.Projects
            .AsNoTracking()
            .Where(p => p.OwnerUserId == user.Id)
            .Select(p => p.Status)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (ownedProjects.Any(s => ActiveProjectStatuses.Contains(s ?? string.Empty)))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(user.OrganisationId)
            && string.Equals(user.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            var orgProjects = await dbContext.Projects
                .AsNoTracking()
                .Where(p => p.AwardedContractorOrgId == user.OrganisationId)
                .Select(p => p.Status)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (orgProjects.Any(s => ActiveProjectStatuses.Contains(s ?? string.Empty)))
            {
                var hasAnotherActivePm = await dbContext.Users
                    .AsNoTracking()
                    .AnyAsync(
                        u => u.Id != user.Id
                             && u.OrganisationId == user.OrganisationId
                             && u.AccountCategory == AccountCategories.ContractorPm
                             && u.AccountState == AccountStates.Active,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!hasAnotherActivePm)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
