using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Governance")]
public class M0SchemaGovernanceTests
{
    [Fact]
    public void Current_baseline_has_one_context_one_snapshot_and_sixteen_ordered_migrations()
    {
        var inventory = SchemaChangeGovernance.InspectRepository(FindRepositoryRoot());

        Assert.True(inventory.Accepted, inventory.Reason);
        Assert.Equal(1, inventory.DbContextCount);
        Assert.Equal(1, inventory.SnapshotCount);
        Assert.Equal(1, inventory.MigrationDirectoryCount);
        Assert.True(inventory.MigrationIds.Count >= 16);
        Assert.Equal(inventory.MigrationIds.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal), inventory.MigrationIds);
        Assert.Equal("20261119093531_InitialIdentityOrganisationProject", inventory.MigrationIds[0]);
        Assert.Equal("20261121023814_AddOptionalModelLineage", inventory.MigrationIds[15]);
    }

    [Fact]
    public void M1_and_m3_extensions_keep_ordered_migrations_and_single_canonical_snapshot()
    {
        var inventory = SchemaChangeGovernance.InspectRepository(FindRepositoryRoot(), expectedTableCount: 101);

        Assert.True(inventory.Accepted, inventory.Reason);
        Assert.Equal(27, inventory.MigrationIds.Count);
        Assert.EndsWith("_AddOidcLoginAttempts", inventory.MigrationIds[16], StringComparison.Ordinal);
        Assert.EndsWith("_AddM102SessionFamilySecurityState", inventory.MigrationIds[17], StringComparison.Ordinal);
        Assert.EndsWith("_AddM3ActivationOutboxAndConfirmationState", inventory.MigrationIds[18], StringComparison.Ordinal);
        Assert.EndsWith("_AddM5MediaUploadIntentsM6FinanceAndUniqueConstraints", inventory.MigrationIds[19], StringComparison.Ordinal);
        Assert.EndsWith("_AddB13CompanyAiDocChunks", inventory.MigrationIds[20], StringComparison.Ordinal);
        Assert.EndsWith("_AddStaffInvitationAssignedProjectIds", inventory.MigrationIds[21], StringComparison.Ordinal);
        Assert.EndsWith("_AddOrganisationFeaturedOnLanding", inventory.MigrationIds[22], StringComparison.Ordinal);
        Assert.EndsWith("_AddStep1SchemaHardening", inventory.MigrationIds[23], StringComparison.Ordinal);
        Assert.EndsWith("_AddPayrollAndProcurementStageLifecycle", inventory.MigrationIds[24], StringComparison.Ordinal);
        Assert.EndsWith("_AddStaffInvitationAvatarUrl", inventory.MigrationIds[25], StringComparison.Ordinal);
        Assert.EndsWith("_AddThreeTierContractorVerification", inventory.MigrationIds[26], StringComparison.Ordinal);
    }

    [Fact]
    public void Competing_snapshot_duplicate_migration_and_second_path_are_rejected()
    {
        using var root = new TempTree();
        var duplicate = root.Create();
        WriteContext(duplicate);
        var migrations = Path.Combine(duplicate, "Migrations");
        Directory.CreateDirectory(migrations);
        WriteMigration(migrations, "20261119093531_First", "20261119093531_Same");
        WriteMigration(migrations, "20261119093532_Second", "20261119093531_Same");
        File.WriteAllText(Path.Combine(migrations, "BuildZyncDbContextModelSnapshot.cs"), "snapshot");

        var duplicateResult = SchemaChangeGovernance.InspectTree(duplicate);
        Assert.False(duplicateResult.Accepted);
        Assert.Contains("Duplicate migration id", duplicateResult.Reason, StringComparison.Ordinal);

        var competing = root.Create();
        WriteContext(competing);
        var competingMigrations = Path.Combine(competing, "Migrations");
        Directory.CreateDirectory(competingMigrations);
        WriteMigration(competingMigrations, "20261119093531_First", "20261119093531_First");
        File.WriteAllText(Path.Combine(competingMigrations, "BuildZyncDbContextModelSnapshot.cs"), "canonical");
        File.WriteAllText(Path.Combine(competingMigrations, "OtherDbContextModelSnapshot.cs"), "competing");

        var competingResult = SchemaChangeGovernance.InspectTree(competing);
        Assert.False(competingResult.Accepted);
        Assert.Equal("A competing model snapshot was found.", competingResult.Reason);

        var secondPath = root.Create();
        WriteContext(secondPath);
        foreach (var name in new[] { "one", "two" })
        {
            var path = Path.Combine(secondPath, name, "Migrations");
            Directory.CreateDirectory(path);
            WriteMigration(path, "20261119093531_First", "20261119093531_First");
        }

        File.WriteAllText(Path.Combine(secondPath, "one", "Migrations", "BuildZyncDbContextModelSnapshot.cs"), "snapshot");
        var secondPathResult = SchemaChangeGovernance.InspectTree(secondPath);
        Assert.False(secondPathResult.Accepted);
        Assert.Equal("A second migration directory is not the canonical chain.", secondPathResult.Reason);
    }

    [Fact]
    public void Crlf_and_lf_migration_text_compare_equal_without_hiding_a_schema_change()
    {
        const string lf = "[Migration(\"20261119093531_First\")]\npublic class First\n{\n}\n";
        var crlf = lf.Replace("\n", "\r\n", StringComparison.Ordinal);

        Assert.True(SchemaChangeGovernance.SameNormalizedText(lf, crlf));
        Assert.False(SchemaChangeGovernance.SameNormalizedText(lf, lf.Replace("First", "Second", StringComparison.Ordinal)));

        using var root = new TempTree();
        var directory = root.Create();
        WriteContext(directory);
        var migrations = Path.Combine(directory, "Migrations");
        Directory.CreateDirectory(migrations);
        File.WriteAllText(Path.Combine(migrations, "20261119093531_First.cs"), crlf);
        File.WriteAllText(Path.Combine(migrations, "BuildZyncDbContextModelSnapshot.cs"), "snapshot\r\n");

        var inventory = SchemaChangeGovernance.InspectTree(directory);
        Assert.True(inventory.Accepted, inventory.Reason);
        Assert.Equal(["20261119093531_First"], inventory.MigrationIds);
    }

    [Fact]
    public void Sample_vendor_behavior_proposal_is_not_approved_or_applied()
    {
        var path = Path.Combine(FindRepositoryRoot(), "docs", "database", "proposals", "SAMPLE-m0-07-external-vendor-behavior.md");
        var gate = SchemaChangeGovernance.ReadProposal(File.ReadAllText(path));

        Assert.True(gate.Complete, gate.Reason);
        Assert.False(gate.Approved);
        Assert.False(gate.Applied);
        Assert.False(gate.MayGenerateMigration);
    }

    [Fact]
    public void Claimed_approval_and_a_missing_field_do_not_authorize_a_migration()
    {
        var approved = SampleMetadata.Replace("approval: NOT APPROVED", "approval: APPROVED", StringComparison.Ordinal)
            .Replace("application: NOT APPLIED", "application: APPLIED", StringComparison.Ordinal);
        var claimed = SchemaChangeGovernance.ReadProposal(approved);
        var missing = SchemaChangeGovernance.ReadProposal(
            string.Join('\n', SampleMetadata.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Where(line => !line.StartsWith("tenant-impact:", StringComparison.Ordinal))));

        Assert.True(claimed.Complete);
        Assert.True(claimed.Approved);
        Assert.True(claimed.Applied);
        Assert.False(claimed.MayGenerateMigration);
        Assert.Contains("cannot approve or apply", claimed.Reason, StringComparison.Ordinal);
        Assert.False(missing.Complete);
        Assert.False(missing.MayGenerateMigration);
        Assert.Contains("tenant-impact", missing.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Procurement_behavior_identifiers_stay_unmapped_to_canonical_string_ids()
    {
        Assert.Equal(typeof(Guid), typeof(ExternalVendorBehavior).GetProperty(nameof(ExternalVendorBehavior.Id))!.PropertyType);
        Assert.Equal(typeof(string), typeof(ExternalVendor).GetProperty(nameof(ExternalVendor.Id))!.PropertyType);
        Assert.Equal(typeof(Guid), typeof(ExternalPurchaseOrderBehavior).GetProperty(nameof(ExternalPurchaseOrderBehavior.Id))!.PropertyType);
        Assert.Equal(typeof(string), typeof(ExternalPurchaseOrder).GetProperty(nameof(ExternalPurchaseOrder.Id))!.PropertyType);
        Assert.Null(typeof(ExternalVendor).GetProperty("OrganisationId"));
        Assert.Null(typeof(ExternalVendorBehavior).GetProperty("OrgId"));
    }

    private const string SampleMetadata = """
        ```metadata
        request-id: FIXTURE
        status: SAMPLE
        approval: NOT APPROVED
        application: NOT APPLIED
        proposer: Dev2
        reviewer: Dev1
        module: Procurement
        rationale: fixture
        affected-tables: none
        field-mapping: unresolved
        api-impact: none
        compatibility: none
        rollout: none
        rollback: none
        tenant-impact: unresolved
        security-impact: none
        tests: none
        migration-order: none
        ```
        """;

    private static void WriteContext(string root) =>
        File.WriteAllText(Path.Combine(root, "Context.cs"), "public class BuildZyncDbContext : DbContext\n{\n}\n");

    private static void WriteMigration(string directory, string fileName, string migrationId) =>
        File.WriteAllText(
            Path.Combine(directory, fileName + ".cs"),
            $"[Migration(\"{migrationId}\")]\npublic class {fileName.Split('_')[1]}Migration\n{{\n}}\n");

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BuildZync.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("BuildZync.sln was not found.");
    }

    private sealed class TempTree : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "buildzync-m0-07-" + Guid.NewGuid().ToString("N"));

        public TempTree() => Directory.CreateDirectory(_root);

        public string Create()
        {
            var path = Path.Combine(_root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
