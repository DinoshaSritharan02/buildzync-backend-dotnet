namespace BuildZync.Application.Identity.GoogleOidc;

public sealed record GoogleOidcProductionAssessment(
    bool ConfigurationComplete,
    bool ProductionAuthenticationEnabled,
    string Blocker);

public static class GoogleOidcProductionGate
{
    public static readonly bool LiveProviderDecisionsApproved = false;

    public static GoogleOidcProductionAssessment Assess(
        IReadOnlyCollection<string>? allowedIssuers,
        IReadOnlyCollection<string>? allowedAudiences,
        int signingKeyCount)
    {
        if (!HasTrustedIssuers(allowedIssuers, out var issuerBlocker))
        {
            return Closed(issuerBlocker);
        }

        if (allowedAudiences is null || !allowedAudiences.Any(audience => !string.IsNullOrWhiteSpace(audience)))
        {
            return Closed("missing_audience");
        }

        if (signingKeyCount < 1)
        {
            return Closed("missing_signing_keys");
        }

        return new GoogleOidcProductionAssessment(
            true,
            LiveProviderDecisionsApproved,
            LiveProviderDecisionsApproved ? "none" : "live_provider_decisions_not_approved");
    }

    private static GoogleOidcProductionAssessment Closed(string blocker) =>
        new(false, false, blocker);

    private static bool HasTrustedIssuers(IReadOnlyCollection<string>? allowedIssuers, out string blocker)
    {
        if (allowedIssuers is null || allowedIssuers.Count == 0 || allowedIssuers.All(string.IsNullOrWhiteSpace))
        {
            blocker = "missing_issuer";
            return false;
        }

        var documented = new HashSet<string>(StringComparer.Ordinal)
        {
            GoogleOidcIssuers.Accounts,
            GoogleOidcIssuers.AccountsLegacy
        };
        if (allowedIssuers.Any(issuer => string.IsNullOrWhiteSpace(issuer) || !documented.Contains(issuer)))
        {
            blocker = "untrusted_issuer";
            return false;
        }

        blocker = "none";
        return true;
    }
}
