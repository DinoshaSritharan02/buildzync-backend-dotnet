using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Application.Identity.Sessions;

/// <summary>Safe, server-derived metadata for one authenticated session family.</summary>
public sealed record SessionFamilySummary(
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastActiveAt,
    DateTimeOffset IdleExpiresAt,
    DateTimeOffset FamilyExpiresAt,
    DateTimeOffset ExpiresAt,
    bool IsCurrent);

/// <summary>
/// Storage boundary for current-user session management. Implementations must scope every
/// query and update by the canonical user id supplied by the authenticated server context.
/// </summary>
public interface ISessionManagementWorkspace
{
    Task<IReadOnlyList<AuthSession>> GetActiveSessionsForUserAsync(
        string canonicalUserId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<int> RevokeOtherActiveFamiliesAsync(
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    Task<int> RevokeCurrentFamilyAsync(
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
}

public static class SessionManagementRules
{
    public static async Task<IReadOnlyList<SessionFamilySummary>> ListCurrentUserSessionsAsync(
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        ISessionManagementWorkspace workspace,
        CancellationToken cancellationToken = default)
    {
        ValidateAuthority(canonicalUserId, currentFamilyId, workspace);

        var activeRows = await workspace.GetActiveSessionsForUserAsync(canonicalUserId, now, cancellationToken);
        return activeRows
            .Where(session => session.RevokedAt is null && session.ExpiresAt > now && session.FamilyExpiresAt > now)
            .Where(session => session.RevokedAt is null && session.ExpiresAt > now)
            .GroupBy(session => session.FamilyId, StringComparer.Ordinal)
            .Select(family =>
            {
                return new SessionFamilySummary(
                    family.Min(session => session.CreatedAt),
                    family.Max(session => session.LastUsedAt is { } lastUsedAt && lastUsedAt > session.CreatedAt
                        ? lastUsedAt
                        : session.CreatedAt),
                    family.Max(session => session.ExpiresAt),
                    family.Max(session => session.FamilyExpiresAt),
                    string.Equals(family.Key, currentFamilyId, StringComparison.Ordinal));
            })
            .OrderByDescending(session => session.LastActiveAt ?? session.CreatedAt)
            .ToArray();
    }

    public static Task<int> RevokeOtherSessionsAsync(
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        ISessionManagementWorkspace workspace,
        CancellationToken cancellationToken = default)
    {
        ValidateAuthority(canonicalUserId, currentFamilyId, workspace);
        return workspace.RevokeOtherActiveFamiliesAsync(canonicalUserId, currentFamilyId, now, cancellationToken);
    }

    public static Task<int> SignOutCurrentSessionAsync(
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        ISessionManagementWorkspace workspace,
        CancellationToken cancellationToken = default)
    {
        ValidateAuthority(canonicalUserId, currentFamilyId, workspace);
        return workspace.RevokeCurrentFamilyAsync(canonicalUserId, currentFamilyId, now, cancellationToken);
    }

    private static void ValidateAuthority(
        string canonicalUserId,
        string currentFamilyId,
        ISessionManagementWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (string.IsNullOrWhiteSpace(canonicalUserId) || string.IsNullOrWhiteSpace(currentFamilyId))
        {
            throw new ArgumentException("A trusted canonical user and current session family are required.");
        }
    }
}
