using System.Security.Claims;
using BuildZync.Application.Identity;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Api.Endpoints.Tender;

/// <summary>
/// Resolves the request actor from the authenticated M1 principal and the active session.
/// A missing principal, session, or account category stays unauthenticated.
/// Client body fields and organisation claims are ignored.
/// </summary>
public static class TenderSessionActor
{
    public static async Task<TenderResolvedActor> ResolveAsync(HttpContext http, CancellationToken cancellationToken)
    {
        var principal = http.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return TenderResolvedActor.Unauthenticated();
        }

        var userId = principal.FindFirst("sub")?.Value;
        var sessionFamilyId = principal.FindFirst("sid")?.Value;
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(sessionFamilyId))
        {
            return TenderResolvedActor.Unauthenticated();
        }

        var resolver = http.RequestServices.GetService<IActiveSessionStateResolver>();
        if (resolver is null)
        {
            return TenderResolvedActor.Unauthenticated();
        }

        var state = await resolver.ResolveAsync(userId, sessionFamilyId, cancellationToken);
        if (state is null || !TryMapRole(state.AccountCategory, out var role))
        {
            return TenderResolvedActor.Unauthenticated();
        }

        return TenderResolvedActor.FromSession(new ActorContext
        {
            UserId = userId,
            Role = role,
            OrganisationId = null,
            MfaVerified = string.Equals(principal.FindFirst("amr")?.Value, "mfa", StringComparison.Ordinal)
        });
    }

    private static bool TryMapRole(string? accountCategory, out ActorRole role)
    {
        if (string.Equals(accountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal))
        {
            role = ActorRole.Owner;
            return true;
        }

        if (string.Equals(accountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            role = ActorRole.ContractorPm;
            return true;
        }

        if (string.Equals(accountCategory, AccountCategories.SiteSupervisor, StringComparison.Ordinal))
        {
            role = ActorRole.SiteSupervisor;
            return true;
        }

        if (string.Equals(accountCategory, AccountCategories.PlatformAdmin, StringComparison.Ordinal))
        {
            role = ActorRole.PlatformAdmin;
            return true;
        }

        role = default;
        return false;
    }
}

public sealed record TenderResolvedActor(bool Authenticated, ActorContext? Actor)
{
    public static TenderResolvedActor Unauthenticated() => new(false, null);

    public static TenderResolvedActor FromSession(ActorContext actor) => new(true, actor);
}
