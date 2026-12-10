using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public class CanonicalIdentityMetadataTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    [Fact]
    public void Identity_project_and_money_metadata_matches_the_reviewed_model_without_opening_a_database()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>().UseNpgsql(ModelOnlyConnectionString, npgsql => npgsql.UseVector()).Options;
        using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var users = Table(model, "users");
        var organisations = Table(model, "organisations");
        var organisationMemberships = Table(model, "organisation_memberships");
        var projects = Table(model, "projects");
        var projectMemberships = Table(model, "project_memberships");
        var externalIdentities = Table(model, "user_external_identities");

        Assert.Equal(64, users.FindProperty("Id")!.GetMaxLength());
        Assert.Equal(64, projects.FindProperty("Id")!.GetMaxLength());
        AssertUnique(users, "email");
        AssertUnique(organisations, "business_reg_no");
        AssertUnique(organisationMemberships, "org_id", "user_id");
        AssertUnique(projects, "project_code");
        AssertUnique(projectMemberships, "project_id", "user_id", "role");
        AssertUnique(externalIdentities, "issuer", "subject");

        var activeExternalLink = externalIdentities.GetIndexes().Single(index =>
            index.IsUnique && Columns(index).SequenceEqual(["user_id", "provider_code"]));
        Assert.Equal("\"link_status\" = 'Active'", activeExternalLink.GetFilter());

        AssertMoney(projects, "BaselineBudgetMinorUnits", nullable: true);
        AssertMoney(projects, "ApprovedContractMinorUnits", nullable: false);
        AssertMoney(projects, "TotalPaidMinorUnits", nullable: false);
        Assert.Contains(
            projects.GetCheckConstraints(),
            check => check.Name == "ck_projects_baseline_budget_minor_units"
                && check.Sql == "baseline_budget_minor_units IS NULL OR baseline_budget_minor_units >= 0");

        var rowVersion = projects.FindProperty("RowVersion")!;
        Assert.Equal("row_version", rowVersion.GetColumnName());
        Assert.Equal("bigint", rowVersion.GetColumnType());
        Assert.Equal(1L, rowVersion.GetDefaultValue());
        Assert.True(rowVersion.IsConcurrencyToken);
        Assert.NotEqual(ValueGenerated.OnUpdate, rowVersion.ValueGenerated);
        Assert.NotEqual(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.DoesNotContain(organisationMemberships.GetForeignKeys(), key => key.PrincipalEntityType == projectMemberships);
        Assert.DoesNotContain(projectMemberships.GetForeignKeys(), key => key.PrincipalEntityType == organisationMemberships);
    }

    private static IEntityType Table(IModel model, string table) =>
        model.GetEntityTypes().Single(entity => entity.GetTableName() == table);

    private static void AssertUnique(IEntityType entity, params string[] columns)
    {
        var match = entity.GetIndexes().Single(index => Columns(index).SequenceEqual(columns));
        Assert.True(match.IsUnique);
        Assert.Null(match.GetFilter());
    }

    private static void AssertMoney(IEntityType entity, string propertyName, bool nullable)
    {
        var property = entity.FindProperty(propertyName)!;
        Assert.Equal(nullable, property.IsNullable);
        Assert.Equal("bigint", property.GetColumnType());
        Assert.True(property.ClrType == typeof(long) || property.ClrType == typeof(long?));
        Assert.NotEqual(typeof(double), property.ClrType);
        Assert.NotEqual(typeof(decimal), property.ClrType);
    }

    private static IEnumerable<string?> Columns(IReadOnlyIndex index) =>
        index.Properties.Select(property => property.GetColumnName());
}
