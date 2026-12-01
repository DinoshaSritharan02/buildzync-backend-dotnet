using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Locks the current agreement model. It does not open a connection or add an outbox table.
/// </summary>
[Trait("Stakeholder", "Governance")]
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public sealed class M3PersistenceDesignTests
{
    [Fact]
    public void Agreement_rows_and_activation_outbox_match_approved_m3_schema()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=9;Database=m3_schema_model_only;Username=model;Password=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var tables = model.GetEntityTypes().Select(entity => entity.GetTableName()).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("agreements", tables);
        Assert.Contains("agreement_signatures", tables);
        Assert.Contains("quotations", tables);
        Assert.Contains("projects", tables);
        Assert.Contains("project_activation_outbox", tables);
        Assert.Null(model.FindEntityType(typeof(BuildZync.Domain.Modules.Tender.AgreementLifecycle.AgreementSnapshot)));

        var agreement = model.FindEntityType(typeof(Agreement))!;
        Assert.NotNull(agreement.FindProperty("QuotationId"));
        Assert.NotNull(agreement.FindProperty("QuotationVersion"));
        Assert.NotNull(agreement.FindProperty("OwnerConfirmedByUserId"));
        Assert.NotNull(agreement.FindProperty("ContractorConfirmedByUserId"));
        Assert.NotNull(agreement.FindProperty("DocumentSha256"));
        Assert.NotNull(agreement.FindProperty("OwnerSigned"));
        Assert.NotNull(agreement.FindProperty("RowVersion"));
        Assert.True(agreement.FindProperty("RowVersion")!.IsConcurrencyToken);
        Assert.DoesNotContain(agreement.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == "ProjectId"));

        var outbox = model.FindEntityType(typeof(ProjectActivationOutboxEvent))!;
        Assert.Contains(outbox.GetIndexes(), idx => idx.IsUnique && idx.Properties.Any(p => p.Name == "EventId"));
        Assert.Contains(outbox.GetIndexes(), idx => idx.IsUnique && idx.Properties.Any(p => p.Name == "ProjectId"));
    }
}

/// <summary>
/// Prepared PostgreSQL activation cases. Each case stays NOT_RUN.
/// </summary>
public static class M3ActivationReadiness
{
    public const string NotRun = "NOT_RUN";

    public const string SkipReason =
        "NOT_RUN. Activation persistence, the outbox table, and legal confirmation evidence are not approved. This skip is not a pass.";

    public static readonly IReadOnlyList<M3ActivationCase> PreparedCases =
    [
        new("same-version-dual-confirmation", "Both parties confirm one agreement version.", NotRun),
        new("stale-revision", "A confirmation of an older fingerprint is rejected.", NotRun),
        new("foreign-party", "A foreign project or contractor cannot confirm.", NotRun),
        new("concurrent-confirmation", "Two confirmations of the same row version produce one winner.", NotRun),
        new("duplicate-activation", "A second activation of the same project does not insert a second event.", NotRun),
        new("rollback", "A failed activation leaves the project, agreement, audit, and outbox unchanged.", NotRun),
        new("outbox-atomicity", "The status change and the outbox row commit together.", NotRun),
        new("duplicate-delivery", "A repeated event id does not create a second active project.", NotRun),
        new("content-integrity", "A changed payment term or exhibit changes the approved content fingerprint.", NotRun)
    ];
}

public sealed record M3ActivationCase(string Id, string PreparedAssertion, string Status);

[Trait("Stakeholder", "Governance")]
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public sealed class M3ActivationReadinessTests
{
    [Fact]
    public void Prepared_activation_cases_remain_not_run()
    {
        Assert.Equal(9, M3ActivationReadiness.PreparedCases.Count);
        Assert.All(M3ActivationReadiness.PreparedCases, item => Assert.Equal(M3ActivationReadiness.NotRun, item.Status));
    }

    [Theory(Skip = M3ActivationReadiness.SkipReason)]
    [MemberData(nameof(Cases))]
    public void Live_activation_case_is_not_authorized(string id)
    {
        throw new InvalidOperationException(M3ActivationReadiness.SkipReason + " Case: " + id);
    }

    public static IEnumerable<object[]> Cases() =>
        M3ActivationReadiness.PreparedCases.Select(item => new object[] { item.Id });
}
