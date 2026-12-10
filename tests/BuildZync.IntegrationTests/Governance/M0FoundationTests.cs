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

[Trait("Stakeholder", "Governance")]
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
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>().UseNpgsql(ModelOnlyConnectionString, npgsql => npgsql.UseVector()).Options;
        using var db = new BuildZyncDbContext(options);
        var entityTypes = db.GetService<IDesignTimeModel>().Model.GetEntityTypes().ToArray();
        var byTable = entityTypes.ToDictionary(entityType => entityType.GetTableName()!, StringComparer.Ordinal);
        var foreignKeys = entityTypes.SelectMany(entityType => entityType.GetForeignKeys()).ToArray();

        Assert.Equal(97, manifest.Mapped.Count);
        Assert.True(entityTypes.Length >= 97);
        foreach (var mappedTable in manifest.Mapped)
        {
            Assert.Contains(mappedTable, byTable.Keys);
        }
        Assert.Contains("oidc_login_attempts", byTable.Keys);
        Assert.Contains("project_activation_outbox", byTable.Keys);
        Assert.Contains("media_upload_intents", byTable.Keys);
        Assert.Contains("company_ai_doc_chunks", byTable.Keys);
        Assert.Equal(101, entityTypes.Length);
        Assert.Equal("company_ai_doc_chunks", Assert.Single(manifest.Blocked).Table);
        Assert.Equal(0, entityTypes.SelectMany(entityType => entityType.GetProperties()).Count(property => property.IsShadowProperty()));
        Assert.Equal(manifest.ForeignKeys.Count + 15, foreignKeys.Length);
        Assert.Equal(3, foreignKeys.Count(foreignKey => foreignKey.DeleteBehavior == DeleteBehavior.Cascade));
        Assert.Equal(foreignKeys.Length - 3, foreignKeys.Count(foreignKey => foreignKey.DeleteBehavior == DeleteBehavior.NoAction));
        Assert.DoesNotContain(foreignKeys, foreignKey => foreignKey.DeleteBehavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade
            && foreignKey.DeclaringEntityType.GetTableName() is not ("organisation_portfolio_items" or "quotation_line_items" or "company_ai_doc_chunks"));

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
            var expectedCount = table.Table switch
            {
                "agreements" => table.Columns.Count + 4,
                "staff_invitations" => table.Columns.Count + 2,
                "daily_site_reports" => table.Columns.Count + 1,
                "variation_requests" => table.Columns.Count + 3,
                "external_payment_records" => table.Columns.Count + 1,
                "digital_handovers" => table.Columns.Count + 5,
                "project_chat_messages" => table.Columns.Count + 1,
                "workforce_members" => table.Columns.Count + 1,
                "attendance_records" => table.Columns.Count + 6,
                "material_requests" => table.Columns.Count + 2,
                "external_purchase_orders" => table.Columns.Count + 5,
                "contractor_expenses" => table.Columns.Count + 1,
                "owner_decision_items" => table.Columns.Count + 1,
                _ => table.Columns.Count
            };
            Assert.Equal(expectedCount, entityType.GetProperties().Count());
            foreach (var column in table.Columns)
            {
                var property = entityType.GetProperty(column.Property);
                Assert.Equal(column.Name, property.GetColumnName());
                var expectedNullable = table.Table == "milestone_claims" && column.Name == "submitted_at"
                    ? true
                    : column.Nullable;
                Assert.Equal(expectedNullable, property.IsNullable);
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
                var expectedColumns = (table.Table, Columns: string.Join(",", index.Columns)) switch
                {
                    ("variation_requests", "request_code") => new[] { "project_id", "request_code" },
                    ("milestone_claims", "claim_number") => new[] { "project_id", "claim_number" },
                    _ => [.. index.Columns]
                };
                var expectedUnique = table.Table == "digital_handovers" && index.Columns.SequenceEqual(["project_id"])
                    ? true
                    : index.Unique;
                var match = entityType.GetIndexes().Single(item =>
                    item.Properties.Select(property => property.GetColumnName()).SequenceEqual(expectedColumns)
                    && item.IsUnique == expectedUnique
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
    public void Ai_registry_indexes_follow_the_dictionary_and_the_snapshot()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>().UseNpgsql(ModelOnlyConnectionString, npgsql => npgsql.UseVector()).Options;
        using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var featureIndexes = model.GetEntityTypes().Single(entity => entity.GetTableName() == "ai_feature_configs").GetIndexes().Where(index => index.IsUnique).ToArray();
        var versionIndexes = model.GetEntityTypes().Single(entity => entity.GetTableName() == "ai_model_versions").GetIndexes().Where(index => index.IsUnique).ToArray();

        Assert.Equal(2, featureIndexes.Length);
        Assert.Contains(featureIndexes, index => Columns(index).SequenceEqual(["org_id", "feature_code"]) && index.GetFilter() is null);
        Assert.Contains(featureIndexes, index => Columns(index).SequenceEqual(["feature_code"]) && index.GetFilter() == "org_id IS NULL");
        Assert.Equal(2, versionIndexes.Length);
        Assert.Contains(versionIndexes, index => Columns(index).SequenceEqual(["org_id", "model_key", "model_version"]) && index.GetFilter() is null);
        Assert.Contains(versionIndexes, index => Columns(index).SequenceEqual(["model_key", "model_version"]) && index.GetFilter() == "org_id IS NULL");
        var snapshotText = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "BuildZyncDbContextModelSnapshot.cs"));
        Assert.Equal(101, Regex.Matches(snapshotText, @"b\.ToTable\(").Count);
        Assert.Contains("b.HasIndex(\"OrgId\", \"FeatureCode\")", snapshotText, StringComparison.Ordinal);
        Assert.Contains("b.HasIndex(\"FeatureCode\")", snapshotText, StringComparison.Ordinal);
        Assert.Contains(".HasFilter(\"org_id IS NULL\")", snapshotText, StringComparison.Ordinal);
        Assert.Contains("b.HasIndex(\"OrgId\", \"ModelKey\", \"ModelVersion\")", snapshotText, StringComparison.Ordinal);
        Assert.Contains("b.HasIndex(\"ModelKey\", \"ModelVersion\")", snapshotText, StringComparison.Ordinal);
    }

    private static IEnumerable<string?> Columns(Microsoft.EntityFrameworkCore.Metadata.IReadOnlyIndex index) =>
        index.Properties.Select(property => property.GetColumnName());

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
        Assert.True(migrationIds.Length >= 16);
        Assert.Equal("20261119093531_InitialIdentityOrganisationProject", migrationIds[0]);
        Assert.Equal("20261119144426_AddIdentityAuthenticationFoundation", migrationIds[1]);
        Assert.Equal("20261120024608_AddPortfolioItemsAndServiceCategories", migrationIds[2]);
        Assert.Equal("20261120041754_AddStaffAndSavedContractors", migrationIds[3]);
        Assert.Equal("20261120042551_AddFileAssetsAndFileDeletionJobs", migrationIds[4]);
        Assert.Equal("20261120050449_AddProjectAccessAndHistory", migrationIds[5]);
        Assert.Equal("20261120055005_AddTenderQuotationsAndAgreements", migrationIds[6]);
        Assert.Equal("20261120171622_AddExecutionTasksAndInspections", migrationIds[7]);
        Assert.Equal("20261120172159_AddWorkforceAndDailyEvidence", migrationIds[8]);
        Assert.Equal("20261120172624_AddProcurementFoundation", migrationIds[9]);
        Assert.Equal("20261120172956_AddOwnerDecisionCycle", migrationIds[10]);
        Assert.Equal("20261120173230_AddCommercialDocumentsAndHandover", migrationIds[11]);
        Assert.Equal("20261120182925_AddClaimsPaymentsAndAdjustments", migrationIds[12]);
        Assert.Equal("20261121022459_AddAdministrationNotificationsAndAudit", migrationIds[13]);
        Assert.Equal("20261121023148_AddAiJobOutputs", migrationIds[14]);
        Assert.Equal("20261121023814_AddOptionalModelLineage", migrationIds[15]);
        if (migrationIds.Length > 16)
        {
            Assert.EndsWith("_AddOidcLoginAttempts", migrationIds[16], StringComparison.Ordinal);
        }
        if (migrationIds.Length > 17)
        {
            Assert.EndsWith("_AddM102SessionFamilySecurityState", migrationIds[17], StringComparison.Ordinal);
        }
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
        Assert.Equal("902903E7D75BECBECD409EA5E8E74A5FE66C417BABA4F456933953B768744FE8", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119093531_InitialIdentityOrganisationProject.cs")));
        Assert.Equal("38DBB4228F7A04C9DDA2E6C8F246D7487E69F75E13D14C68B090B63D5D7C8BE8", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119093531_InitialIdentityOrganisationProject.Designer.cs")));
        Assert.Equal("209CDCB23E0CA6CBC41B6BCBA0E8F063787EAD7461FF5ACC4BF04C8070079AE0", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119144426_AddIdentityAuthenticationFoundation.cs")));
        Assert.Equal("70A36A1446EBF3263C2E434090BEAA47409D51B6C159ECBC3AB100D7DD1C2AB9", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261119144426_AddIdentityAuthenticationFoundation.Designer.cs")));
        Assert.Equal("10F4A6A4B68371F9FBF891A0E2FB19BA99454D474C5EDA0B157A1123411B507E", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120024608_AddPortfolioItemsAndServiceCategories.cs")));
        Assert.Equal("E3C49119AD4DCFDFE89647BEF095BBA163FF89ED5CB456D8A43483BEB1CBC5F9", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120024608_AddPortfolioItemsAndServiceCategories.Designer.cs")));
        Assert.Equal("10C37A98EACF15C96FA54EEB7AE1C721AA1E023839B855181847C6D9B8CC3274", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120041754_AddStaffAndSavedContractors.cs")));
        Assert.Equal("483412FF9E9EC6E3382B6A5A319B33C6FCFCCD57B2AED7FEF9CECC11E42A00CE", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120041754_AddStaffAndSavedContractors.Designer.cs")));
        Assert.Equal("CA7C4048BF304F1B2819B403794FA409E75EA0E1A7B79A46424B23D8C3FEDA31", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120042551_AddFileAssetsAndFileDeletionJobs.cs")));
        Assert.Equal("06C7CFC722A1E1ABAE6371E6018D260DF27FCA06DDAC6052CDA3D60DD65A491E", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120042551_AddFileAssetsAndFileDeletionJobs.Designer.cs")));
        Assert.Equal("0B40830BC90FBE881F89E66D9B4A6E75CC9C6DAE92A06D2CF13E4B54D57C7DCD", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120050449_AddProjectAccessAndHistory.cs")));
        Assert.Equal("4984B0E959E0F01CEFA878867EF18BF89322F821A3A8FAE1E871E7407F61E9E0", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120050449_AddProjectAccessAndHistory.Designer.cs")));
        Assert.Equal("267C9DEC14D483C99333ABE34F61E7452F715F31EB8EB120E180F68C3EC6F4B8", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120055005_AddTenderQuotationsAndAgreements.cs")));
        Assert.Equal("B52CB3FD58A2A52BA4CD4306FBEB1549C05D14659B741A4404DC2056B566BFB6", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120055005_AddTenderQuotationsAndAgreements.Designer.cs")));
        Assert.Equal("184FE34E51BD64ADF5C7788BC0F032FFBC61CBCC2F7E45C54F963C50F7F33393", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120171622_AddExecutionTasksAndInspections.cs")));
        Assert.Equal("423D19A3F6C45F8EF765C9F358059733681135B6F8B51265DBF5F95959586F58", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120171622_AddExecutionTasksAndInspections.Designer.cs")));
        Assert.Equal("1C13DAA1A7E1227F9A200F0F8A23EE3B4C3D7D83B85DFCF3CFD7BADDC24811BD", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120172159_AddWorkforceAndDailyEvidence.cs")));
        Assert.Equal("8FDB0C682FD382EE3137F856F4F16E4DE7C83698B6992B73552F2A74949CAE82", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120172159_AddWorkforceAndDailyEvidence.Designer.cs")));
        Assert.Equal("7A35092A26D1E55AF55777A85E1B4AB70C6B2735691121B0AAE2B8397CA70BE0", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120172624_AddProcurementFoundation.cs")));
        Assert.Equal("2A4FD144E238FCD04301C296E5B3043309860E286363DCBD44645A2566B3591F", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120172624_AddProcurementFoundation.Designer.cs")));
        Assert.Equal("04501D4480E47AF7B288888A79ADADF6472A7E2A80AB6DAD16916A7C2AE71657", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120172956_AddOwnerDecisionCycle.cs")));
        Assert.Equal("DE2FA09CB490776F595A1B31BFFCDDF9C1001049086892B9B166C783A4E35C91", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120172956_AddOwnerDecisionCycle.Designer.cs")));
        Assert.Equal("AFAAE3A973D4D6B517F224D68A51CB7D3824987C5930FE02588C918D7FA98248", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120173230_AddCommercialDocumentsAndHandover.cs")));
        Assert.Equal("BAA1EC0A219B46DBCF0FC26B85F034DEA6A16492DE807712239BB81FF88A50FF", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120173230_AddCommercialDocumentsAndHandover.Designer.cs")));
        Assert.Equal("686D8E1C08B56467F96C870B4119951E3F475E2FEE64B0908C5457D664250EAE", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120182925_AddClaimsPaymentsAndAdjustments.cs")));
        Assert.Equal("8F316954D9E572A18DFFBCF776455AEA4A992B3C400EE43C18737006EE7963F2", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261120182925_AddClaimsPaymentsAndAdjustments.Designer.cs")));
        Assert.Equal("EA33254B22DE7083CB3A1EBD74FC7D631563A4E4B1DA898DFFB7342CC53E7D12", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261121022459_AddAdministrationNotificationsAndAudit.cs")));
        Assert.Equal("9ACFA49A5A3F518EC56E38551B5F1953A03EDAC4D47A77CFF9B7E85EAA8C2294", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261121022459_AddAdministrationNotificationsAndAudit.Designer.cs")));
        Assert.Equal("B1330D00F9580A825B3461B0F231BA5A7BE196573A2CE42ED2D0FA49D8A6F736", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261121023148_AddAiJobOutputs.cs")));
        Assert.Equal("CFD6DAF984F66DC1230FD2B82D63B844F6B592E381796DE6F75E784475D79AEF", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261121023148_AddAiJobOutputs.Designer.cs")));
        Assert.Equal("0BD23A9658A803344BA1F071ECE79C31A4CB4DC84D16EA268A0A882EA24368B8", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261121023814_AddOptionalModelLineage.cs")));
        Assert.Equal("129E78ECF884B9687CCE376DE059FFDDBD66123EFB9926E20C6042C85E025F54", HashFile(Path.Combine(repositoryRoot, "src", "BuildZync.Infrastructure", "Persistence", "Migrations", "20261121023814_AddOptionalModelLineage.Designer.cs")));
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
        Assert.Equal(101, Regex.Matches(snapshot, @"b\.ToTable\(").Count);
        Assert.Contains("oidc_login_attempts", snapshot, StringComparison.Ordinal);
        Assert.Contains("media_upload_intents", snapshot, StringComparison.Ordinal);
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
        Assert.Contains("project_tasks", snapshot, StringComparison.Ordinal);
        Assert.Contains("b.HasOne(\"BuildZync.Domain.Modules.Execution.ProjectTask\", null)", snapshot, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(\"TaskId\")", snapshot, StringComparison.Ordinal);
        Assert.Contains("owner_decision_items", snapshot, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(\"LinkedDecisionId\")", snapshot, StringComparison.Ordinal);
        Assert.Contains("verification_requests", snapshot, StringComparison.Ordinal);
        Assert.Contains("ai_feature_configs", snapshot, StringComparison.Ordinal);
        Assert.Contains("ai_model_versions", snapshot, StringComparison.Ordinal);
        Assert.Contains("company_ai_doc_chunks", snapshot, StringComparison.Ordinal);
        var expectedHash = Regex.Matches(snapshot, @"b\.ToTable\(").Count switch
        {
            98 => "ABE75D24D7BCDD888F00B1262BEA1D42C77FF244EFF8D148ED6EBD5E3761AE14",
            99 => "7A858A5B8429CCF28038D03DED6E4C71312F28AE4D8371D6B209BBD68AF18D1C",
            100 => "428E80310679B03440A30980EE47E74E2ACACD1022675A5C2C51785DD60252CF",
            101 => "6F151F5733457BAF164F863E7151CE05F7E32ABE74663454E01DE698DC5DF2CE",
            _ => "66F63E19569AAB3A1972864F47154BBD5B664BFA82F0FD84DB5E6A9E486B2FA8"
        };
        Assert.Equal(expectedHash, HashFile(snapshotPath));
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
    public void Program_registers_one_health_route_and_does_not_migrate_at_startup()
    {
        var repositoryRoot = FindRepositoryRoot();
        var program = File.ReadAllText(Path.Combine(repositoryRoot, "src", "BuildZync.Api", "Program.cs"));
        var solution = File.ReadAllText(Path.Combine(repositoryRoot, "BuildZync.sln"));

        Assert.Equal(1, CountOccurrences(program, "MapBuildZyncHealth("));
        Assert.DoesNotContain("MapBuildZyncHealthEndpoints(", program, StringComparison.Ordinal);
        Assert.DoesNotContain("Database.Migrate", program, StringComparison.Ordinal);
        Assert.Contains("AddBuildZyncApplication(", program, StringComparison.Ordinal);
        Assert.Contains("AddBuildZyncPersistence(", program, StringComparison.Ordinal);
        Assert.Contains("AddExecutionAndAdminPolicies(", program, StringComparison.Ordinal);
        Assert.Contains("MapActiveProjectSkeletonEndpoints(", program, StringComparison.Ordinal);
        Assert.Contains("MapAdminGovernanceSkeletonEndpoints(", program, StringComparison.Ordinal);
        foreach (var project in new[]
        {
            "BuildZync.Api",
            "BuildZync.Application",
            "BuildZync.Contracts",
            "BuildZync.Domain",
            "BuildZync.Infrastructure",
        })
        {
            Assert.Contains($"{project}.csproj", solution, StringComparison.Ordinal);
        }

        var services = new ServiceCollection();
        services.AddBuildZyncApplication();
        Assert.Throws<InvalidOperationException>(() => services.AddBuildZyncApplication());
    }

    [Fact]
    public async Task Development_and_production_hosts_keep_one_health_route_and_dev2_skeletons()
    {
        await using var development = CreateHost("Development");
        using var developmentClient = development.CreateClient();
        var developmentHealth = await developmentClient.GetAsync("/health");
        var developmentBody = await developmentHealth.Content.ReadFromJsonAsync<HealthStatus>();
        var developmentDatabase = await developmentClient.GetAsync("/health/db");
        var openApi = await developmentClient.GetAsync("/openapi/v1.json");
        var activeModules = await developmentClient.GetAsync("/v1/active/modules");
        var adminModules = await developmentClient.GetAsync("/v1/admin/modules");
        var activeSkeleton = await developmentClient.GetAsync($"/v1/active/projects/{Guid.NewGuid():D}/planning");

        Assert.Equal(HttpStatusCode.OK, developmentHealth.StatusCode);
        Assert.Equal("healthy", developmentBody?.Status);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, developmentDatabase.StatusCode);
        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
        Assert.Equal(HttpStatusCode.OK, activeModules.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminModules.StatusCode);
        Assert.Contains("LIVE_DB_BACKED", await activeModules.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, activeSkeleton.StatusCode);

        await using var production = CreateHost("Production");
        using var productionClient = production.CreateClient();
        var productionHealth = await productionClient.GetAsync("/health");
        var productionDatabase = await productionClient.GetAsync("/health/db");
        var productionOpenApi = await productionClient.GetAsync("/openapi/v1.json");
        var productionActive = await productionClient.GetAsync("/v1/active/modules");

        Assert.Equal(HttpStatusCode.OK, productionHealth.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, productionDatabase.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, productionOpenApi.StatusCode);
        Assert.Equal(HttpStatusCode.OK, productionActive.StatusCode);
    }

    [Fact]
    public async Task Development_openapi_exposes_bearer_security_and_non_null_request_bodies()
    {
        await using var development = CreateHost("Development");
        using var client = development.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        var bearerScheme = root.GetProperty("components")
            .GetProperty("securitySchemes")
            .GetProperty("Bearer");
        Assert.Equal("http", bearerScheme.GetProperty("type").GetString());
        Assert.Equal("bearer", bearerScheme.GetProperty("scheme").GetString());

        var paths = root.GetProperty("paths");
        var ownerRegisterRequestSchema = paths.GetProperty("/v1/auth/owner/register")
            .GetProperty("post")
            .GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        Assert.True(ownerRegisterRequestSchema.TryGetProperty("$ref", out var ownerRef));
        Assert.Equal("#/components/schemas/OwnerRegisterRequest", ownerRef.GetString());
        Assert.False(ownerRegisterRequestSchema.TryGetProperty("oneOf", out _));

        var signInPost = paths.GetProperty("/v1/auth/sign-in").GetProperty("post");
        var signInReqSchema = signInPost.GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        Assert.Equal("#/components/schemas/ContractorSignInRequest", signInReqSchema.GetProperty("$ref").GetString());

        var signIn200Schema = signInPost.GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        Assert.Equal("#/components/schemas/ContractorSignInResponse", signIn200Schema.GetProperty("$ref").GetString());

        var meSecurity = paths.GetProperty("/v1/me")
            .GetProperty("get")
            .GetProperty("security");
        Assert.True(meSecurity.GetArrayLength() > 0);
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

    private static WebApplicationFactory<Program> CreateHost(string environment) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
        });

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static IEnumerable<string?> ReferencedNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(reference => reference.Name);

    [Fact]
    public void Canonical_migration_hash_treats_crlf_as_lf_and_detects_source_changes()
    {
        var source = "migrationBuilder.CreateTable(\n    name: \"users\");\n"u8.ToArray();
        var crlf = new byte[source.Length + CountLf(source)];
        var target = 0;
        foreach (var value in source)
        {
            if (value == (byte)'\n')
            {
                crlf[target++] = (byte)'\r';
            }

            crlf[target++] = value;
        }

        Assert.Equal(HashCanonicalBytes(source), HashCanonicalBytes(crlf));

        var changed = "migrationBuilder.CreateTable(\n    name: \"accounts\");\n"u8.ToArray();
        Assert.NotEqual(HashCanonicalBytes(source), HashCanonicalBytes(changed));
    }

    private static int CountLf(byte[] content) => content.Count(value => value == (byte)'\n');

    private static string HashFile(string path) => HashCanonicalBytes(File.ReadAllBytes(path));

    private static string HashCanonicalBytes(byte[] content)
    {
        var normalized = new List<byte>(content.Length);
        for (var index = 0; index < content.Length; index++)
        {
            if (content[index] == (byte)'\r' && index + 1 < content.Length && content[index + 1] == (byte)'\n')
            {
                continue;
            }

            normalized.Add(content[index]);
        }

        return Convert.ToHexString(SHA256.HashData(normalized.ToArray()));
    }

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
