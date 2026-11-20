namespace BuildZync.Domain.Modules.Administration;

public class CompanyAiVault
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string VaultName { get; set; }

    public string Status { get; set; } = "Active";

    public string EmbeddingModel { get; set; } = "text-embedding-004";

    public string ChunkingStrategy { get; set; } = "SemanticMarkdown_512";

    public int TokenBudgetMonthly { get; set; } = 1000000;

    public int TokensConsumedCurrentMonth { get; set; } = 0;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
