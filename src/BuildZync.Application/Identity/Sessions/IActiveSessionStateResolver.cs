namespace BuildZync.Application.Identity.Sessions;

public sealed record ActiveSessionState(string AccountCategory);

/// <summary>
/// Resolves current account and session-family state from trusted persistence for each
/// protected request. A null result means that the account/session is not active.
/// </summary>
public interface IActiveSessionStateResolver
{
    ValueTask<ActiveSessionState?> ResolveAsync(
        string canonicalUserId,
        string sessionFamilyId,
        CancellationToken cancellationToken = default);
}
