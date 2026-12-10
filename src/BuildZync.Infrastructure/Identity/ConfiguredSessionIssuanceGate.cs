using BuildZync.Application.Identity.Sessions;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Host-configured session issuance gate that keeps issuance disabled
/// unless explicitly enabled alongside a configured signing provider.
/// </summary>
public sealed class ConfiguredSessionIssuanceGate(bool isIssuanceApproved) : ISessionIssuanceGate
{
    public bool IsIssuanceApproved { get; } = isIssuanceApproved;
}
