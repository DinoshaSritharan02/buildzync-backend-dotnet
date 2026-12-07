namespace BuildZync.Domain.Modules.Organisations;

public class Organisation
{
    public required string Id { get; set; }

    public required string OwnerPmUserId { get; set; }

    public required string LegalName { get; set; }

    public required string TradingName { get; set; }

    public required string BusinessRegNo { get; set; }

    public required string CidaGrade { get; set; }

    public required string LocationSummary { get; set; }

    public required string HeadOfficeAddress { get; set; }

    public required List<string> ServiceCategories { get; set; }

    public required List<string> ServiceDistricts { get; set; }

    public int ExperienceYears { get; set; }

    public int? OnTimeRatePct { get; set; }

    public decimal? RatingAvg { get; set; }

    public int ReviewCount { get; set; }

    public int CompletedBuildsCount { get; set; }

    public string? Bio { get; set; }

    public string? ThumbnailUrl { get; set; }

    public string? CoverImageUrl { get; set; }

    public required string VerificationState { get; set; }

    public string AccountStatus { get; set; } = "Active";

    public string? VerifiedScopeLabel { get; set; }

    public DateOnly? VerificationExpiresAt { get; set; }

    public bool FeaturedOnLanding { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }
}
