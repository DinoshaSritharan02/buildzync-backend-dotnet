namespace BuildZync.IntegrationTests;

/// <summary>
/// Prepared live Admin journey. M7-10 is not accepted. This list is not execution evidence.
/// </summary>
public static class M7LiveAdminReadiness
{
    public const bool EndToEndAccepted = false;

    public const string NotRun = "NOT_RUN";

    public const string SkipReason =
        "NOT_RUN. The Admin credential, MFA channel, signing key, Dev2 governance write, and Dev7 session are not jointly authorized. This skip is not a pass.";

    public static readonly IReadOnlyList<M7LiveAdminCase> PreparedCases =
    [
        new("valid-mfa", "A server-verified Admin MFA challenge can open one governance session.", NotRun),
        new("wrong-mfa", "A wrong MFA code does not open a session.", NotRun),
        new("replayed-mfa", "A consumed MFA challenge cannot be presented again.", NotRun),
        new("revoked-session", "A revoked Admin session cannot call governance.", NotRun),
        new("non-admin", "An Owner or Contractor token cannot call governance.", NotRun),
        new("verification-review", "An MFA Admin can read an allowed verification case.", NotRun),
        new("verification-decision", "One decision stores the Admin actor and reason.", NotRun),
        new("conflicting-decision", "A repeated decision follows the approved conflict rule.", NotRun),
        new("audit-retained", "The audit row remains after a later decision.", NotRun),
        new("commercial-denied", "The Admin session cannot select a quotation or confirm an agreement.", NotRun)
    ];
}

public sealed record M7LiveAdminCase(string Id, string PreparedAssertion, string Status);

[Trait("Stakeholder", "Admin")]
public sealed class M7LiveAdminReadinessTests
{
    [Fact]
    public void Admin_end_to_end_journey_is_not_accepted()
    {
        Assert.False(M7LiveAdminReadiness.EndToEndAccepted);
        Assert.Equal(10, M7LiveAdminReadiness.PreparedCases.Count);
        Assert.All(M7LiveAdminReadiness.PreparedCases, item => Assert.Equal(M7LiveAdminReadiness.NotRun, item.Status));
    }

    [Theory(Skip = M7LiveAdminReadiness.SkipReason)]
    [MemberData(nameof(Cases))]
    public void Live_admin_journey_is_not_authorized(string id)
    {
        throw new InvalidOperationException(M7LiveAdminReadiness.SkipReason + " Case: " + id);
    }

    public static IEnumerable<object[]> Cases() =>
        M7LiveAdminReadiness.PreparedCases.Select(item => new object[] { item.Id });
}
