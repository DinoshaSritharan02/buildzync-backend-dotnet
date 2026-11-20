namespace BuildZync.Domain.Modules.Administration;

public class AiFeatureConfig
{
    public required string Id { get; set; }

    public string? OrgId { get; set; }

    public required string FeatureCode { get; set; }

    public bool Enabled { get; set; } = false;

    public string? ProviderModelId { get; set; }

    public string? PromptTemplateVersion { get; set; }

    public string? EmbeddingModelId { get; set; }

    public int RequestsPerHour { get; set; } = 60;

    public long? TokenBudgetMonthly { get; set; }

    public bool ReviewRequired { get; set; } = true;

    public int? RetentionDays { get; set; }

    public string AccessPolicyJson { get; set; } = "{}";

    public int ConfigVersion { get; set; } = 1;

    public string? UpdatedByUserId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
