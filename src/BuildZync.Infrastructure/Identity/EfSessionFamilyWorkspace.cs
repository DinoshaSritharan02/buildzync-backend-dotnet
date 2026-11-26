using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Identity;

/// <summary>Atomic, per-account admission for new refresh-token families.</summary>
public sealed class EfSessionFamilyWorkspace(BuildZyncDbContext dbContext) : ISessionFamilyWorkspace
{
    public async Task<bool> TryCreateFamilyAsync(AuthSession newFamily, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newFamily);
        if (string.IsNullOrWhiteSpace(newFamily.Id)
            || string.IsNullOrWhiteSpace(newFamily.UserId)
            || string.IsNullOrWhiteSpace(newFamily.FamilyId)
            || string.IsNullOrWhiteSpace(newFamily.RefreshTokenHash))
        {
            return false;
        }

        await using var transaction = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var now = DateTimeOffset.UtcNow;
        newFamily.CreatedAt = now;
        User? user;
        if (dbContext.Database.IsRelational())
        {
            user = await dbContext.Users
                .FromSqlInterpolated($"SELECT * FROM users WHERE id = {newFamily.UserId} FOR UPDATE")
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);
        }
        else
        {
            user = await dbContext.Users
                .AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == newFamily.UserId, cancellationToken);
        }

        if (user is null || user.AccountState != AccountStates.Active)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            return false;
        }

        var limits = SessionFamilyPolicy.For(user.AccountCategory);
        if (user.AccountCategory == AccountCategories.PlatformAdmin
            && (!user.MfaEnabled
                || newFamily.MfaVerifiedAt is not { } verifiedAt
                || verifiedAt > now
                || now - verifiedAt > TimeSpan.FromMinutes(5)))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            return false;
        }

        var activeFamilyCount = await dbContext.Set<AuthSession>()
            .Where(session => session.UserId == user.Id
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && session.FamilyExpiresAt > now)
            .Select(session => session.FamilyId)
            .Distinct()
            .CountAsync(cancellationToken);
        if (!SessionFamilyPolicy.CanAddFamily(user.AccountCategory, activeFamilyCount))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            return false;
        }

        var absoluteExpiry = now + limits.AbsoluteLifetime;
        newFamily.FamilyExpiresAt = absoluteExpiry;
        newFamily.ExpiresAt = SessionFamilyPolicy.IdleExpiry(user.AccountCategory, now, absoluteExpiry);
        newFamily.UserTokenVersion = user.TokenVersion;
        if (user.AccountCategory != AccountCategories.PlatformAdmin)
        {
            newFamily.MfaVerifiedAt = null;
        }

        dbContext.Set<AuthSession>().Add(newFamily);
        await dbContext.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return true;
    }
}
