namespace BuildZync.IntegrationTests;

/// <summary>
/// Prepared PostgreSQL cases for M5-14. Each case stays NOT_RUN. This list is not execution evidence.
/// </summary>
public static class M5LiveDatabaseReadiness
{
    public const string NotRun = "NOT_RUN";

    public const string SkipReason =
        "NOT_RUN. M5 PostgreSQL replay, storage, and provider checks stay blocked until a disposable database and an approved schema delta are authorized. This skip is not a pass.";

    public static readonly IReadOnlyList<M5LiveDatabaseCase> PreparedCases =
    [
        new("supervisor-other-project", "A supervisor assigned to project A cannot read project B evidence.", NotRun),
        new("revoked-supervisor", "A revoked assignment cannot download a previously visible object.", NotRun),
        new("owner-unpublished", "An owner query returns no unpublished or returned evidence.", NotRun),
        new("pm-other-firm", "A PM cannot read another organisation's private media.", NotRun),
        new("ai-tenant-boundary", "A vault query cannot return another organisation's chunks.", NotRun),
        new("published-immutable", "Updating a published evidence row is rejected.", NotRun),
        new("return-preserves-history", "A correction insert leaves the returned row unchanged.", NotRun),
        new("duplicate-publication", "A second publish of the same revision is rejected.", NotRun),
        new("object-scope", "A known object key without a scoped grant is denied.", NotRun),
        new("admin-project-media", "Platform admin cannot read project-private media.", NotRun)
    ];
}

public sealed record M5LiveDatabaseCase(string Id, string PreparedAssertion, string Status);

[Trait("Stakeholder", "Governance")]
public sealed class M5LiveDatabaseReadinessTests
{
    [Fact]
    public void Prepared_database_cases_remain_not_run()
    {
        Assert.Equal(10, M5LiveDatabaseReadiness.PreparedCases.Count);
        Assert.All(M5LiveDatabaseReadiness.PreparedCases, item => Assert.Equal(M5LiveDatabaseReadiness.NotRun, item.Status));
    }

    [Theory(Skip = M5LiveDatabaseReadiness.SkipReason)]
    [MemberData(nameof(Cases))]
    public void Live_database_case_is_not_authorized(string id)
    {
        throw new InvalidOperationException(M5LiveDatabaseReadiness.SkipReason + " Case: " + id);
    }

    public static IEnumerable<object[]> Cases() =>
        M5LiveDatabaseReadiness.PreparedCases.Select(item => new object[] { item.Id });
}
