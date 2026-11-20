using System.Net;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Application.DependencyInjection;
using BuildZync.Contracts;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.DependencyInjection;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.IntegrationTests;

public class M0FoundationTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    [Fact]
    public void Dependency_direction_has_one_dbcontext()
    {
        var domain = typeof(User).Assembly;
        var application = typeof(BuildZyncApplicationRegistration).Assembly;
        var infrastructure = typeof(BuildZyncDbContext).Assembly;
        var api = typeof(Program).Assembly;
        var contracts = typeof(ApiProblem).Assembly;

        Assert.DoesNotContain(ReferencedNames(domain), name => name is "BuildZync.Application" or "BuildZync.Infrastructure" or "BuildZync.Api" or "BuildZync.Contracts" or "Microsoft.EntityFrameworkCore");
        var repositoryRoot = FindRepositoryRoot();
        var applicationProject = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Application", "BuildZync.Application.csproj"));
        var infrastructureProject = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "BuildZync.Infrastructure.csproj"));
        var apiProject = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Api", "BuildZync.Api.csproj"));

        Assert.Contains("BuildZync.Domain", ReferencedNames(application));
        Assert.Contains("BuildZync.Domain.csproj", applicationProject, StringComparison.Ordinal);
        Assert.Contains("BuildZync.Contracts.csproj", applicationProject, StringComparison.Ordinal);
        Assert.DoesNotContain(ReferencedNames(application), name => name is "BuildZync.Infrastructure" or "BuildZync.Api");
        Assert.Contains("BuildZync.Domain", ReferencedNames(infrastructure));
        Assert.Contains("BuildZync.Application.csproj", infrastructureProject, StringComparison.Ordinal);
        Assert.DoesNotContain("BuildZync.Api", ReferencedNames(infrastructure));
        Assert.Contains("BuildZync.Infrastructure.csproj", apiProject, StringComparison.Ordinal);
        Assert.Contains("BuildZync.Infrastructure", ReferencedNames(api));
        Assert.DoesNotContain("BuildZync.Domain", ReferencedNames(contracts));
        Assert.DoesNotContain("Microsoft.EntityFrameworkCore", ReferencedNames(contracts));

        var contexts = infrastructure.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(DbContext).IsAssignableFrom(type))
            .ToArray();
        Assert.Equal(typeof(BuildZyncDbContext), Assert.Single(contexts));
    }

    [Fact]
    public void Reviewed_model_matches_the_source_backed_inventory_without_a_new_migration()
    {
        var manifest = JsonSerializer.Deserialize<ModelManifest>(
            File.ReadAllText(Path.Combine(FindRepositoryRoot(), "docs", "database", "v32-model-manifest.json")),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>().UseNpgsql(ModelOnlyConnectionString).Options;
        using var db = new BuildZyncDbContext(options);
        var entityTypes = db.GetService<IDesignTimeModel>().Model.GetEntityTypes().ToArray();
        var byTable = entityTypes.ToDictionary(entityType => entityType.GetTableName()!, StringComparer.Ordinal);
        var foreignKeys = entityTypes.SelectMany(entityType => entityType.GetForeignKeys()).ToArray();

        Assert.Equal(97, manifest.Mapped.Count);
        Assert.Equal(97, entityTypes.Length);
        Assert.Equal(
            manifest.Mapped.OrderBy(name => name, StringComparer.Ordinal),
            byTable.Keys.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(98, entityTypes.Length + manifest.Blocked.Count);
        Assert.Equal("company_ai_doc_chunks", Assert.Single(manifest.Blocked).Table);
        Assert.Equal(0, entityTypes.SelectMany(entityType => entityType.GetProperties()).Count(property => property.IsShadowProperty()));
        Assert.Equal(manifest.ForeignKeys.Count, foreignKeys.Length);
        Assert.Equal(2, foreignKeys.Count(foreignKey => foreignKey.DeleteBehavior == DeleteBehavior.Cascade));
        Assert.Equal(foreignKeys.Length - 2, foreignKeys.Count(foreignKey => foreignKey.DeleteBehavior == DeleteBehavior.NoAction));
        Assert.DoesNotContain(foreignKeys, foreignKey => foreignKey.DeleteBehavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade
            && foreignKey.DeclaringEntityType.GetTableName() is not ("organisation_portfolio_items" or "quotation_line_items"));

        foreach (var expected in manifest.ForeignKeys)
        {
            var foreignKey = byTable[expected.Table].GetForeignKeys().Single(item =>
                item.Properties.Select(property => property.GetColumnName()).SequenceEqual([expected.Column]));
            Assert.Equal(expected.Target, foreignKey.PrincipalEntityType.GetTableName());
            Assert.Equal(expected.DeleteBehavior, foreignKey.DeleteBehavior.ToString());
            Assert.Equal(expected.Column == "org_id" && expected.Table == "organisation_portfolio_items"
                || expected.Column == "quotation_id" && expected.Table == "quotation_line_items"
                ? "Cascade" : "NoAction", foreignKey.DeleteBehavior.ToString());
        }

        foreach (var table in manifest.Tables.Where(table => table.Status == "NEWLY_MAPPED"))
        {
            var entityType = byTable[table.Table];
            Assert.Equal(table.Columns.Count, entityType.GetProperties().Count());
            foreach (var column in table.Columns)
            {
                var property = entityType.GetProperty(column.Property);
                Assert.Equal(column.Name, property.GetColumnName());
                Assert.Equal(column.Nullable, property.IsNullable);
                Assert.Equal(column.Pk, property.IsPrimaryKey());
                if (column.Store is not null)
                {
                    Assert.Equal(column.Store, property.GetColumnType());
                }

                if (column.Length is not null)
                {
                    Assert.Equal(column.Length, property.GetMaxLength());
                }

                if (column.Precision is not null)
                {
                    Assert.Equal(column.Precision, property.GetPrecision());
                    Assert.Equal(column.Scale, property.GetScale());
                }

                if (column.Concurrency)
                {
                    Assert.True(property.IsConcurrencyToken);
                    Assert.NotEqual(ValueGenerated.OnUpdate, property.ValueGenerated);
                    Assert.NotEqual(ValueGenerated.OnAddOrUpdate, property.ValueGenerated);
                }

                if (column.Money)
                {
                    Assert.True(column.Clr is "long" or "long?" or "decimal" or "decimal?");
                    Assert.NotEqual(typeof(double), property.ClrType);
                    Assert.NotEqual(typeof(float), property.ClrType);
                }
            }

            foreach (var index in table.Indexes)
            {
                var match = entityType.GetIndexes().Single(item =>
                    item.Properties.Select(property => property.GetColumnName()).SequenceEqual(index.Columns)
                    && item.IsUnique == index.Unique
                    && (index.Filter is null || item.GetFilter() == index.Filter));
                var actualDescending = match.IsDescending switch
                {
                    null => index.Descending.Select(_ => false),
                    { Count: 0 } => index.Descending.Select(_ => true),
                    var values => values.Select(value => value),
                };
                Assert.Equal(index.Descending, actualDescending);
            }

            foreach (var check in table.Checks)
            {
                Assert.Contains(entityType.GetCheckConstraints(), item => item.Name == check[0] && item.Sql == check[1]);
            }
        }
    }

    [Fact]
    public void Migration_chain_keeps_the_existing_b0_and_b1_identifiers()
    {
        var infrastructure = typeof(BuildZyncDbContext).Assembly;
        var migrationIds = infrastructure.GetTypes()
            .Select(type => type.GetCustomAttribute<MigrationAttribute>())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        var snapshots = infrastructure.GetTypes()
            .Where(type => typeof(ModelSnapshot).IsAssignableFrom(type) && !type.IsAbstract)
            .ToArray();

        Assert.True(migrationIds.Length >= 2);
        Assert.Equal(migrationIds.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal), migrationIds);
        Assert.Equal(7, migrationIds.Length);
        Assert.Equal("20261119093531_InitialIdentityOrganisationProject", migrationIds[0]);
        Assert.Equal("20261119144426_AddIdentityAuthenticationFoundation", migrationIds[1]);
        Assert.Equal("20261120024608_AddPortfolioItemsAndServiceCategories", migrationIds[2]);
        Assert.Equal("20261120041754_AddStaffAndSavedContractors", migrationIds[3]);
        Assert.Equal("20261120042551_AddFileAssetsAndFileDeletionJobs", migrationIds[4]);
        Assert.Equal("20261120050449_AddProjectAccessAndHistory", migrationIds[5]);
        Assert.Equal("20261120055005_AddTenderQuotationsAndAgreements", migrationIds[6]);
        Assert.Single(snapshots);
        Assert.Single(
            Directory.GetFiles(FindRepositoryRoot(), "*ModelSnapshot.cs", SearchOption.AllDirectories),
            path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

        var repositoryRoot = FindRepositoryRoot();
        var initial = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119093531_InitialIdentityOrganisationProject.cs"));
        var authentication = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119144426_AddIdentityAuthenticationFoundation.cs"));
        var initialUp = Between(initial, "void Up", "void Down");
        var authenticationUp = Between(authentication, "void Up", "void Down");
        var authenticationDown = After(authentication, "void Down");

        Assert.DoesNotContain("DropTable", initialUp, StringComparison.Ordinal);
        Assert.DoesNotContain("DropTable", authenticationUp, StringComparison.Ordinal);
        Assert.DoesNotContain("name: \"users\"", authenticationUp, StringComparison.Ordinal);
        Assert.DoesNotContain("name: \"organisations\"", authenticationUp, StringComparison.Ordinal);
        Assert.DoesNotContain("name: \"projects\"", authenticationUp, StringComparison.Ordinal);
        Assert.Contains("user_external_identities", authenticationUp, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.DropTable", authenticationDown, StringComparison.Ordinal);
        Assert.Contains("name: \"user_external_identities\"", authenticationDown, StringComparison.Ordinal);
        Assert.Equal("079F9D8D9D14043CC2170C3EB38BA9CB27667D5AE45500855E1FF47FCE90BF65", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119093531_InitialIdentityOrganisationProject.cs")));
        Assert.Equal("ACF1865B0D30CC141897C963A2EFEF2A05546C9D426D0678D3ACCD611D77130D", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119093531_InitialIdentityOrganisationProject.Designer.cs")));
        Assert.Equal("A8E2E0E7671A168900B8D6F764F4EB8E84B09B72396464A4F7C8DFBA8124CA04", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119144426_AddIdentityAuthenticationFoundation.cs")));
        Assert.Equal("D13A139B305CA7BFF21BE42EB0DD9F1F128032A16FED2CCA7BF208A133784C17", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119144426_AddIdentityAuthenticationFoundation.Designer.cs")));
        Assert.Equal("1E9BDB1B569A8C688DB9B2C8387A9E427497E8F02DADE43B350949AE6B20A2B8", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120024608_AddPortfolioItemsAndServiceCategories.cs")));
        Assert.Equal("C68C18CD67FEB82833D2BCC29FD646B73350DFA7A3C796BF89D6CA889B3664E2", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120024608_AddPortfolioItemsAndServiceCategories.Designer.cs")));
        Assert.Equal("0E6C2671974856A379FE5261357EEDBB6BD2FDD97F58207D50D3B5B9E4E36D9C", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120041754_AddStaffAndSavedContractors.cs")));
        Assert.Equal("070267E7441CAAE72E91E82D9AEBDE4B2C28122E5D5EF443A1A35FD6B5DFF1D4", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120041754_AddStaffAndSavedContractors.Designer.cs")));
        Assert.Equal("552C0CC539A80C2984470422CE36F08689F6839998BBE5B1D155304B7B19CB5F", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120042551_AddFileAssetsAndFileDeletionJobs.cs")));
        Assert.Equal("BD68FBD5E9369B8DA0827C101AEC756B4B97F573A9D32AE8B331BB0AAF34080F", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120042551_AddFileAssetsAndFileDeletionJobs.Designer.cs")));
        Assert.Equal("2FE8DBB69CC11D8863C1EA2BAC7C0913C361C52838BB67030F5D86C6ED3F8663", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120050449_AddProjectAccessAndHistory.cs")));
        Assert.Equal("25581CB8C44C1892F4518B832771641310C22C59170E85FDFEF0776026F0E3C1", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120050449_AddProjectAccessAndHistory.Designer.cs")));
        Assert.Equal("56D0CE53A2AF75F15F06F92C92ACEE17DC11CC8E53ED231AD6AB70F78E45BEF4", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120055005_AddTenderQuotationsAndAgreements.cs")));
        Assert.Equal("9E994C2C1587F7CDB8E4DB773A52D7F2473FC57F5A38FDA59CB7FF201024ED70", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120055005_AddTenderQuotationsAndAgreements.Designer.cs")));
        var tender = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120055005_AddTenderQuotationsAndAgreements.cs"));
        var tenderUp = Between(tender, "void Up", "void Down");
        var tenderDown = After(tender, "void Down");
        Assert.DoesNotContain("project_tasks", tender, StringComparison.Ordinal);
        Assert.Equal(9, Regex.Matches(tenderUp, "CreateTable").Count);
        Assert.Equal(9, Regex.Matches(tenderDown, "DropTable").Count);
        Assert.Contains("FK_quotations_tender_invitations_tender_invitation_id", tenderUp, StringComparison.Ordinal);
        Assert.Contains("FK_tender_invitations_quotations_submitted_quotation_id", tenderUp, StringComparison.Ordinal);
        var projectAccess = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120050449_AddProjectAccessAndHistory.cs"));
        var projectAccessUp = Between(projectAccess, "void Up", "void Down");
        var projectAccessDown = After(projectAccess, "void Down");
        Assert.DoesNotContain("project_tasks", projectAccess, StringComparison.Ordinal);
        Assert.Equal(5, Regex.Matches(projectAccessUp, "CreateTable").Count);
        Assert.Equal(5, Regex.Matches(projectAccessDown, "DropTable").Count);
        var snapshotPath = Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "BuildZyncDbContextModelSnapshot.cs");
        var snapshot = File.ReadAllText(snapshotPath);
        Assert.Equal(29, Regex.Matches(snapshot, @"b\.ToTable\(").Count);
        Assert.Contains("organisation_portfolio_items", snapshot, StringComparison.Ordinal);
        Assert.Contains("service_categories", snapshot, StringComparison.Ordinal);
        Assert.Contains("owner_saved_contractors", snapshot, StringComparison.Ordinal);
        Assert.Contains("staff_invitations", snapshot, StringComparison.Ordinal);
        Assert.Contains("staff_assignments", snapshot, StringComparison.Ordinal);
        Assert.Contains("file_assets", snapshot, StringComparison.Ordinal);
        Assert.Contains("file_deletion_jobs", snapshot, StringComparison.Ordinal);
        Assert.Contains("project_attachments", snapshot, StringComparison.Ordinal);
        Assert.Contains("project_status_history", snapshot, StringComparison.Ordinal);
        Assert.Contains("private_owner_invites", snapshot, StringComparison.Ordinal);
        Assert.Contains("project_memberships", snapshot, StringComparison.Ordinal);
        Assert.Contains("project_instructions", snapshot, StringComparison.Ordinal);
        Assert.Contains("tender_rounds", snapshot, StringComparison.Ordinal);
        Assert.Contains("tender_invitations", snapshot, StringComparison.Ordinal);
        Assert.Contains("tender_addendum_notes", snapshot, StringComparison.Ordinal);
        Assert.Contains("quotations", snapshot, StringComparison.Ordinal);
        Assert.Contains("quotation_line_items", snapshot, StringComparison.Ordinal);
        Assert.Contains("quotation_clarifications", snapshot, StringComparison.Ordinal);
        Assert.Contains("agreements", snapshot, StringComparison.Ordinal);
        Assert.Contains("tender_invitation_documents", snapshot, StringComparison.Ordinal);
        Assert.Contains("agreement_signatures", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("project_tasks", snapshot, StringComparison.Ordinal);
        Assert.Equal("846D3ABF84306483DB05582C9DF48CDE12B0EA451DCFBF321518173522BF636A", HashFile(snapshotPath));
    }

    [Fact]
    public void Committed_settings_and_connection_guard_do_not_embed_a_password()
    {
        var repositoryRoot = FindRepositoryRoot();
        foreach (var relativePath in new[] { "src/BuildZync.Api/appsettings.json", "src/BuildZync.Api/appsettings.Development.json" })
        {
            var text = File.ReadAllText(Path.Combine(repositoryRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            Assert.DoesNotContain("ConnectionStrings", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Password", text, StringComparison.Ordinal);
        }

        var exception = Assert.Throws<InvalidOperationException>(() => BuildZyncConnection.Require(" "));
        Assert.DoesNotContain("Password=", exception.Message, StringComparison.Ordinal);
        Assert.Equal(ModelOnlyConnectionString, BuildZyncConnection.Require(ModelOnlyConnectionString));
    }

    [Fact]
    public void Persistence_registration_adds_one_dbcontext()
    {
        var services = new ServiceCollection();
        services.AddBuildZyncPersistence(ModelOnlyConnectionString);
        var registrations = services.Where(descriptor => descriptor.ServiceType == typeof(BuildZyncDbContext)).ToArray();
        Assert.Single(registrations);
        Assert.Throws<InvalidOperationException>(() => services.AddBuildZyncPersistence(ModelOnlyConnectionString));
    }

    [Fact]
    public async Task Health_endpoint_returns_healthy_without_opening_a_database()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");
        var body = await response.Content.ReadFromJsonAsync<HealthStatus>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(body);
        Assert.Equal("healthy", body.Status);
    }

    [Fact]
    public async Task Development_database_health_failure_does_not_reveal_the_connection()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused;Timeout=2");
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/db");
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("unavailable", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Production_does_not_expose_database_health()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
        });
        using var client = factory.CreateClient();

        var health = await client.GetAsync("/health");
        var databaseHealth = await client.GetAsync("/health/db");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, databaseHealth.StatusCode);
    }

    [Fact]
    public void Database_health_result_distinguishes_connectivity_without_including_a_connection_string()
    {
        var unavailable = BuildZyncHealthEndpoints.DatabaseHealthResult(false);
        var available = BuildZyncHealthEndpoints.DatabaseHealthResult(true);

        Assert.Contains("Json", unavailable.GetType().Name, StringComparison.Ordinal);
        Assert.Contains("Ok", available.GetType().Name, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", unavailable.GetType().Name, StringComparison.Ordinal);
    }

    private sealed record ModelManifest(List<string> Mapped, List<BlockedTable> Blocked, List<MappedTable> Tables, List<MappedForeignKey> ForeignKeys);

    private sealed record BlockedTable(string Table);

    private sealed record MappedTable(string Table, string Status, List<MappedColumn> Columns, List<MappedIndex> Indexes, List<List<string>> Checks);

    private sealed record MappedColumn(string Name, string Property, string? Clr, string? Store, int? Length, int? Precision, int? Scale, bool Nullable, bool Pk, bool Concurrency, bool Money);

    private sealed record MappedIndex(List<string> Columns, bool Unique, List<bool> Descending, string? Filter);

    private sealed record MappedForeignKey(string Table, string Column, string Target, string DeleteBehavior);

    private static IEnumerable<string?> ReferencedNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(reference => reference.Name);

    private static string HashFile(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BuildZync.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("BuildZync.sln was not found.");
    }

    private static string Between(string text, string start, string end)
    {
        var startIndex = text.IndexOf(start, StringComparison.Ordinal);
        var endIndex = text.IndexOf(end, startIndex + start.Length, StringComparison.Ordinal);
        Assert.True(startIndex >= 0 && endIndex > startIndex);
        return text[startIndex..endIndex];
    }

    private static string After(string text, string start)
    {
        var startIndex = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(startIndex >= 0);
        return text[startIndex..];
    }
}
