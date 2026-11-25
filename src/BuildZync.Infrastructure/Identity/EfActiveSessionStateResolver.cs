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
        var user = await dbContext.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == canonicalUserId && candidate.AccountState == AccountStates.Active)
            .Select(candidate => new { candidate.Id, candidate.AccountCategory })
            .SingleOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var familyIsActive = await dbContext.Set<AuthSession>()
            .AsNoTracking()
            .AnyAsync(session =>
                session.UserId == user.Id
                && session.FamilyId == sessionFamilyId
                && session.RevokedAt == null
                && session.ExpiresAt > now,
                cancellationToken);

        return familyIsActive ? new ActiveSessionState(user.AccountCategory) : null;
    }
}
