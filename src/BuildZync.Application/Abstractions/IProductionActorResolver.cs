using BuildZync.Domain.Common;

namespace BuildZync.Application.Abstractions;

/// <summary>
/// Resolves a server-verified <see cref="ActorContext"/> from an authenticated session
/// principal and PostgreSQL membership state.
/// </summary>
public interface IProductionActorResolver
{
    Task<ActorContext?> ResolveFromSessionAsync(
        string canonicalUserId,
        string sessionFamilyId,
        bool mfaVerified,
        CancellationToken cancellationToken = default);
}
