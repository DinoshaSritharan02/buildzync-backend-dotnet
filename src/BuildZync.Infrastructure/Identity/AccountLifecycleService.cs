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

/// <summary>
/// Manages authenticated user self-service account security and lifecycle operations:
/// password updates and safe account deactivation (revokes active sessions and blocks sign-in).
/// </summary>
public sealed class AccountLifecycleService(
    BuildZyncDbContext dbContext,
    IContractorPasswordHasher passwordHasher,
    ILogger<AccountLifecycleService> logger)
{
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
