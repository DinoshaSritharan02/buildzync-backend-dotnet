namespace BuildZync.IntegrationTests;

/// <summary>
/// Prepared PostgreSQL cases for M6-21. Each case stays NOT_RUN. This list is not execution evidence.
/// </summary>
public static class M6LiveDatabaseReadiness
{
    public const string NotRun = "NOT_RUN";

    public const string SkipReason =
        "NOT_RUN. M6 financial migration replay stays blocked until a disposable database and approved tax, rounding, and allocation rules exist. This skip is not a pass.";

    public static readonly IReadOnlyList<M6LiveDatabaseCase> PreparedCases =
    [
        new("duplicate-payment", "A repeated payment reference or allocation does not create a second posted amount.", NotRun),
        new("concurrent-approval", "Two claim approvals of the same row version produce one winner.", NotRun),
        new("stale-revision", "A stale claim or variation row version is rejected.", NotRun),
        new("partial-rollback", "A failed allocation does not leave a partial posted total.", NotRun),
        new("unauthorized-finance", "An unrelated owner or contractor cannot read the project ledger.", NotRun),
        new("margin-confidential", "Owner and admin projections omit wages, rates, and margins.", NotRun),
        new("null-versus-zero", "A null BOQ amount stays unpriced and is not stored as zero.", NotRun),
        new("overflow", "A minor-unit value outside signed 64-bit range is rejected.", NotRun),
        new("invalid-decimal", "A rupee decimal string is rejected.", NotRun),
        new("stable-history", "A new claim or variation revision does not rewrite the prior total.", NotRun),
        new("migration-compat", "Existing bigint amounts survive a fresh upgrade without scale conversion.", NotRun),
        new("cross-tenant", "A contractor cannot read another organisation's cost or payment rows.", NotRun)
    ];
}

public sealed record M6LiveDatabaseCase(string Id, string PreparedAssertion, string Status);

[Trait("Stakeholder", "Governance")]
public sealed class M6LiveDatabaseReadinessTests
{
    [Fact]
    public void Prepared_financial_database_cases_remain_not_run()
    {
        Assert.Equal(12, M6LiveDatabaseReadiness.PreparedCases.Count);
        Assert.All(M6LiveDatabaseReadiness.PreparedCases, item => Assert.Equal(M6LiveDatabaseReadiness.NotRun, item.Status));
    }

    [Theory(Skip = M6LiveDatabaseReadiness.SkipReason)]
    [MemberData(nameof(Cases))]
    public void Live_financial_database_case_is_not_authorized(string id)
    {
        throw new InvalidOperationException(M6LiveDatabaseReadiness.SkipReason + " Case: " + id);
    }

    public static IEnumerable<object[]> Cases() =>
        M6LiveDatabaseReadiness.PreparedCases.Select(item => new object[] { item.Id });
}
