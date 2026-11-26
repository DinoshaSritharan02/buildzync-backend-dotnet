namespace BuildZync.IntegrationTests;

/// <summary>
/// Prepared live-bearer cases. Every case stays NOT_RUN until M1 supplies a real issuer,
/// certificate, issued token, and active session. This list is not execution evidence.
/// </summary>
public static class M2LiveBearerReadiness
{
    public const string NotRun = "NOT_RUN";

    public const string SkipReason =
        "NOT_RUN. Live bearer acceptance stays blocked until an approved HTTPS issuer, a managed non-exportable signing certificate, a token from the legitimate issuance flow, and an authorized active session are present. This skip is not a pass.";

    public static readonly IReadOnlyList<M2LiveBearerCase> PreparedCases =
    [
        new("signed-bearer-active-session", "Accept only a certificate-signed bearer whose sub and sid match an active session.", NotRun),
        new("expired-session", "Reject an expired session with HTTP 401.", NotRun),
        new("revoked-session", "Reject a revoked session with HTTP 401.", NotRun),
        new("mismatched-session", "Reject a sid that does not match the stored session family.", NotRun),
        new("foreign-owner-denial", "Deny a bearer whose user is not the stored project owner.", NotRun),
        new("non-member-contractor-denial", "Deny a ContractorPM bearer with no active membership of the invited firm.", NotRun),
        new("client-organisation-claim-ignored", "Leave ActorContext.OrganisationId null when the token or request carries an org claim.", NotRun)
    ];
}

public sealed record M2LiveBearerCase(string Id, string PreparedAssertion, string Status);
