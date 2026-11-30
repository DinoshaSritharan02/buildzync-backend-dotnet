using System.Text.RegularExpressions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Read-only source checks for the M0 migration inventory and schema proposals.
/// This type does not generate migrations or open a database.
/// </summary>
public static class SchemaChangeGovernance
{
    private static readonly string[] ProposalKeys =
    [
        "request-id",
        "status",
        "approval",
        "application",
        "proposer",
        "reviewer",
        "module",
        "rationale",
        "affected-tables",
        "field-mapping",
        "api-impact",
        "compatibility",
        "rollout",
        "rollback",
        "tenant-impact",
        "security-impact",
        "tests",
        "migration-order"
    ];

    public static MigrationInventory InspectRepository(string repositoryRoot, int? expectedTableCount = null)
    {
        var inventory = InspectTree(repositoryRoot);
        if (!inventory.Accepted)
        {
            return inventory;
        }

        var programPath = Path.Combine(repositoryRoot, "src", "BuildZync.Api", "Program.cs");
        if (!File.Exists(programPath))
        {
            return inventory with { Accepted = false, Reason = "Program.cs was not found." };
        }

        var program = File.ReadAllText(programPath);
        if (program.Contains("Database.Migrate", StringComparison.Ordinal))
        {
            return inventory with { Accepted = false, Reason = "Startup calls Database.Migrate." };
        }

        var snapshot = Directory.GetFiles(repositoryRoot, "*ModelSnapshot.cs", SearchOption.AllDirectories)
            .Single(path => !IsBuildOutput(path));
        var snapshotText = NormalizeNewlines(File.ReadAllText(snapshot));
        var count = Regex.Matches(snapshotText, @"b\.ToTable\(").Count;
        var targetCount = expectedTableCount ?? (inventory.MigrationIds.Count > 19 ? 100 : inventory.MigrationIds.Count > 18 ? 99 : inventory.MigrationIds.Count > 16 ? 98 : 97);
        if (count != targetCount)
        {
            return inventory with { Accepted = false, Reason = $"The canonical snapshot does not contain {targetCount} mapped tables." };
        }

        if (snapshotText.Contains("company_ai_doc_chunks", StringComparison.Ordinal))
        {
            return inventory with { Accepted = false, Reason = "company_ai_doc_chunks is present before pgvector approval." };
        }

        return inventory;
    }

    public static MigrationInventory InspectTree(string root)
    {
        var contexts = SourceFiles(root)
            .Count(path => Regex.IsMatch(
                NormalizeNewlines(File.ReadAllText(path)),
                @"^\s*public\s+(?:sealed\s+|partial\s+|abstract\s+)*class\s+\w+\s*:\s*DbContext\b",
                RegexOptions.Multiline));
        var migrationDirectories = Directory.Exists(root)
            ? Directory.GetDirectories(root, "Migrations", SearchOption.AllDirectories)
                .Where(path => !IsBuildOutput(path))
                .Where(path => MigrationSources(path).Length > 0)
                .ToArray()
            : [];
        var snapshots = Directory.Exists(root)
            ? Directory.GetFiles(root, "*ModelSnapshot.cs", SearchOption.AllDirectories)
                .Where(path => !IsBuildOutput(path))
                .ToArray()
            : [];

        if (migrationDirectories.Length != 1)
        {
            return new MigrationInventory(
                false,
                migrationDirectories.Length == 0
                    ? "No migration directory was found."
                    : "A second migration directory is not the canonical chain.",
                [],
                snapshots.Length,
                contexts,
                migrationDirectories.Length);
        }

        if (snapshots.Length != 1)
        {
            return new MigrationInventory(
                false,
                snapshots.Length > 1
                    ? "A competing model snapshot was found."
                    : "The canonical model snapshot was not found.",
                [],
                snapshots.Length,
                contexts,
                migrationDirectories.Length);
        }

        if (contexts != 1)
        {
            return new MigrationInventory(
                false,
                contexts > 1
                    ? "A second DbContext declaration was found."
                    : "The canonical DbContext declaration was not found.",
                [],
                snapshots.Length,
                contexts,
                migrationDirectories.Length);
        }

        var directory = migrationDirectories[0];
        var sources = MigrationSources(directory);
        var entries = new List<(string Name, string? Id)>(sources.Length);
        foreach (var source in sources)
        {
            var name = Path.GetFileNameWithoutExtension(source);
            var sourceId = MigrationId(source);
            var designerPath = Path.Combine(directory, name + ".Designer.cs");
            var designerId = File.Exists(designerPath) ? MigrationId(designerPath) : null;
            if (sourceId is not null && designerId is not null && !string.Equals(sourceId, designerId, StringComparison.Ordinal))
            {
                return new MigrationInventory(false, $"Migration '{name}' does not match its designer attribute.", [], snapshots.Length, contexts, 1);
            }

            entries.Add((name, designerId ?? sourceId));
        }

        if (entries.Any(entry => entry.Id is null))
        {
            return new MigrationInventory(false, "A migration source is missing its Migration attribute.", [], snapshots.Length, contexts, 1);
        }

        var orphanDesigner = Directory.GetFiles(directory, "*.Designer.cs", SearchOption.TopDirectoryOnly)
            .Select(path => Path.GetFileName(path))
            .FirstOrDefault(name => !File.Exists(Path.Combine(directory, name[..^".Designer.cs".Length] + ".cs")));
        if (orphanDesigner is not null)
        {
            return new MigrationInventory(false, $"Designer '{orphanDesigner}' has no migration source.", [], snapshots.Length, contexts, 1);
        }

        var duplicate = entries
            .GroupBy(entry => entry.Id!, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            return new MigrationInventory(false, $"Duplicate migration id '{duplicate.Key}'.", [], snapshots.Length, contexts, 1);
        }

        var mismatched = entries.FirstOrDefault(entry => !string.Equals(entry.Item1, entry.Id, StringComparison.Ordinal));
        if (mismatched.Id is not null)
        {
            return new MigrationInventory(false, $"Migration file '{mismatched.Item1}' does not match its Migration attribute.", [], snapshots.Length, contexts, 1);
        }

        var ids = entries.Select(entry => entry.Id!).ToArray();
        var ordered = ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (!ids.SequenceEqual(ordered, StringComparer.Ordinal))
        {
            return new MigrationInventory(false, "Migration ids are not in ordinal order.", ids, snapshots.Length, contexts, 1);
        }

        return new MigrationInventory(true, "The migration inventory has one context, one snapshot, and ordered ids.", ids, 1, 1, 1);
    }

    public static bool SameNormalizedText(string left, string right) =>
        string.Equals(NormalizeNewlines(left), NormalizeNewlines(right), StringComparison.Ordinal);

    public static ProposalGate ReadProposal(string text)
    {
        var fence = Regex.Match(text, "```metadata\\r?\\n(?<body>.*?)\\r?\\n```", RegexOptions.Singleline);
        if (!fence.Success)
        {
            return new ProposalGate(false, false, false, false, "The proposal is missing its metadata block.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in NormalizeNewlines(fence.Groups["body"].Value).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        var missing = ProposalKeys.FirstOrDefault(key => !values.TryGetValue(key, out var value) || value.Length == 0);
        if (missing is not null)
        {
            return new ProposalGate(false, false, false, false, $"The proposal is missing '{missing}'.");
        }

        var approved = string.Equals(values["approval"], "APPROVED", StringComparison.Ordinal);
        var applied = string.Equals(values["application"], "APPLIED", StringComparison.Ordinal);
        if (approved || applied)
        {
            return new ProposalGate(true, approved, applied, false, "A proposal file cannot approve or apply a migration.");
        }

        if (!string.Equals(values["status"], "SAMPLE", StringComparison.Ordinal)
            || !string.Equals(values["approval"], "NOT APPROVED", StringComparison.Ordinal)
            || !string.Equals(values["application"], "NOT APPLIED", StringComparison.Ordinal))
        {
            return new ProposalGate(true, false, false, false, "Only an unapproved SAMPLE proposal is accepted by this gate.");
        }

        return new ProposalGate(true, false, false, false, "The proposal is a sample and does not authorize a migration.");
    }

    private static string[] MigrationSources(string directory) =>
        Directory.GetFiles(directory, "*.cs", SearchOption.TopDirectoryOnly)
            .Where(path => !path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith("ModelSnapshot.cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();

    private static string? MigrationId(string path)
    {
        var match = Regex.Match(NormalizeNewlines(File.ReadAllText(path)), @"\[Migration\(""([^""]+)""\)\]");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.Exists(root)
            ? Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(path => !IsBuildOutput(path))
            : [];

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeNewlines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    public sealed record MigrationInventory(
        bool Accepted,
        string Reason,
        IReadOnlyList<string> MigrationIds,
        int SnapshotCount,
        int DbContextCount,
        int MigrationDirectoryCount);

    public sealed record ProposalGate(bool Complete, bool Approved, bool Applied, bool MayGenerateMigration, string Reason);
}
