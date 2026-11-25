using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// EF persistence adapter for refresh-session operations. This adapter is not a
/// session issuer and does not activate the approval-gated production session issuer.
/// session issuer and does not activate the OPEN_POLICY production session gate.
/// </summary>
public sealed class EfRefreshSessionWorkspace(BuildZyncDbContext dbContext) : IRefreshSessionWorkspace
{
    public AuthSession? FindByRefreshHash(string hash) => dbContext.Set<AuthSession>()
        .AsNoTracking()
        .SingleOrDefault(session => session.RefreshTokenHash == hash);

    public void Revoke(AuthSession session, DateTimeOffset at)
    {
        dbContext.Set<AuthSession>()
            .Where(candidate => candidate.Id == session.Id && candidate.RevokedAt == null)
            .ExecuteUpdate(update => update.SetProperty(candidate => candidate.RevokedAt, at));
    }

    public void RevokeFamily(string familyId, DateTimeOffset at)
    {
        dbContext.Set<AuthSession>()
            .Where(session => session.FamilyId == familyId && session.RevokedAt == null)
            .ExecuteUpdate(update => update.SetProperty(session => session.RevokedAt, at));
    }

    public void Add(AuthSession session)
    {
        dbContext.Set<AuthSession>().Add(session);
        dbContext.SaveChanges();
    }

    public bool TryRotateAtomically(AuthSession current, AuthSession replacement, DateTimeOffset at)
    {
        if (!string.Equals(current.UserId, replacement.UserId, StringComparison.Ordinal)
            || !string.Equals(current.FamilyId, replacement.FamilyId, StringComparison.Ordinal)
            || replacement.ExpiresAt <= at)
        {
            return false;
        }

        using var transaction = dbContext.Database.BeginTransaction();
        var consumed = dbContext.Database.ExecuteSqlInterpolated(
            $"""
            UPDATE auth_sessions
            SET revoked_at = {at}, last_used_at = {at}
            WHERE id = {current.Id}
              AND user_id = {current.UserId}
              AND family_id = {current.FamilyId}
              AND refresh_token_hash = {current.RefreshTokenHash}
              AND revoked_at IS NULL
              AND expires_at > {at}
            """);

        if (consumed != 1)
        {
            transaction.Rollback();
            return false;
        }

        try
        {
            dbContext.Set<AuthSession>().Add(replacement);
            dbContext.SaveChanges();
            transaction.Commit();
            return true;
        }
        catch
        {
            dbContext.Entry(replacement).State = EntityState.Detached;
            throw;
        }
    }
}
