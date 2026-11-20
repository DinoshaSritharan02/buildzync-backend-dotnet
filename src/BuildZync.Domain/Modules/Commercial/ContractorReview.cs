namespace BuildZync.Domain.Modules.Commercial;

public class ContractorReview
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string OrgId { get; set; }

    public required string OwnerUserId { get; set; }

    public int? RatingOverall { get; set; }

    public int? RatingPunctuality { get; set; }

    public int? RatingQuality { get; set; }

    public int? RatingBudget { get; set; }

    public required string ReviewTitle { get; set; }

    public required string ReviewText { get; set; }

    public bool IsPublic { get; set; } = true;

    public bool VerifiedByPlatform { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
