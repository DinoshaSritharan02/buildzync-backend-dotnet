using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Identity;

public sealed class EfActiveSessionStateResolver(BuildZyncDbContext dbContext) : IActiveSessionStateResolver
{
    public async ValueTask<ActiveSessionState?> ResolveAsync(
        string canonicalUserId,
        string sessionFamilyId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var user = await dbContext.Users
                .AsNoTracking()
                .Where(candidate => candidate.Id == canonicalUserId && candidate.AccountState == AccountStates.Active)
                .Select(candidate => new { candidate.Id, candidate.AccountCategory, candidate.MfaEnabled, candidate.TokenVersion })
                .SingleOrDefaultAsync(cancellationToken);

            if (user is null)
            {
                return null;
            }

            var now = DateTimeOffset.UtcNow;
            var adminMaxLifetime = SessionFamilyPolicy.For(AccountCategories.PlatformAdmin).AbsoluteLifetime;
            DateTimeOffset? familyStartedAt = null;
            if (user.AccountCategory == AccountCategories.PlatformAdmin)
            {
                familyStartedAt = await dbContext.Set<AuthSession>()
                    .AsNoTracking()
                    .Where(session => session.UserId == user.Id && session.FamilyId == sessionFamilyId)
                    .Select(session => (DateTimeOffset?)session.CreatedAt)
                    .MinAsync(cancellationToken);
                if (familyStartedAt is null)
                {
                    return null;
                }
            }

            var familyIsActive = await dbContext.Set<AuthSession>()
                .AsNoTracking()
                .AnyAsync(session =>
                    session.UserId == user.Id
                    && session.FamilyId == sessionFamilyId
                    && session.RevokedAt == null
                    && session.UserTokenVersion == user.TokenVersion
                    && session.ExpiresAt > now
                    && session.FamilyExpiresAt > now
                    && (user.AccountCategory != AccountCategories.PlatformAdmin
                        || (user.MfaEnabled
                            && session.MfaVerifiedAt != null
                            && session.MfaVerifiedAt <= familyStartedAt!.Value
                            && familyStartedAt.Value - session.MfaVerifiedAt <= TimeSpan.FromMinutes(5)
                            && session.CreatedAt - session.MfaVerifiedAt <= adminMaxLifetime)),
                    cancellationToken);

            return familyIsActive ? new ActiveSessionState(user.AccountCategory) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
