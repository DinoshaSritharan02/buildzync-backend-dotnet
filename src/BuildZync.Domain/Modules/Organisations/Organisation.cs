namespace BuildZync.Domain.Modules.Organisations;

public static class ContractorVerificationTiers
{
    public const string None = "None";
    public const string IdentityVerified = "IdentityVerified";
    public const string BusinessVerified = "BusinessVerified";
    public const string CidaVerified = "CidaVerified";

    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return None;
        return raw.Trim() switch
        {
            "IdentityVerified" or "Identity Verified" or "Tier1" or "1" => IdentityVerified,
            "BusinessVerified" or "Business Verified" or "Tier2" or "2" => BusinessVerified,
            "CidaVerified" or "CIDA Verified" or "Tier3" or "3" => CidaVerified,
            _ => None
        };
    }

    public static int Rank(string? tier) => Normalize(tier) switch
    {
        IdentityVerified => 1,
        BusinessVerified => 2,
        CidaVerified => 3,
        _ => 0
    };

    public static string DefaultScopeLabel(string tier, string? cidaGrade = null) => Normalize(tier) switch
    {
        IdentityVerified => "Identity Verified — Independent Builder",
        BusinessVerified => "Business Verified — Registered Construction Firm",
        CidaVerified => !string.IsNullOrWhiteSpace(cidaGrade) && !string.Equals(cidaGrade, "Pending", StringComparison.OrdinalIgnoreCase)
            ? $"CIDA Verified • Grade {cidaGrade.Trim()}"
            : "CIDA Verified — Registered Contractor",
        _ => string.Empty
    };
}

public class Organisation
{
    public required string Id { get; set; }

    public required string OwnerPmUserId { get; set; }

    public required string LegalName { get; set; }

    public required string TradingName { get; set; }

    public required string BusinessRegNo { get; set; }

    public required string CidaGrade { get; set; }

    public string? CidaRegNo { get; set; }

    public string? CidaSpecialty { get; set; }

    public DateOnly? CidaExpiresAt { get; set; }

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

    public string VerificationTier { get; set; } = ContractorVerificationTiers.None;

    public string AccountStatus { get; set; } = "Active";

    public string? VerifiedScopeLabel { get; set; }

    public DateOnly? VerificationExpiresAt { get; set; }

    public bool FeaturedOnLanding { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public string GetEffectiveVerificationTier(DateOnly asOf)
    {
        var normalized = ContractorVerificationTiers.Normalize(VerificationTier);
        if (normalized == ContractorVerificationTiers.CidaVerified)
        {
            var cidaExpiry = CidaExpiresAt ?? VerificationExpiresAt;
            if (cidaExpiry.HasValue && cidaExpiry.Value < asOf)
            {
                return ContractorVerificationTiers.BusinessVerified;
            }
            return ContractorVerificationTiers.CidaVerified;
        }

        if (normalized != ContractorVerificationTiers.None)
        {
            return normalized;
        }

        // Legacy compatibility for rows created before VerificationTier existed
        if (string.Equals(VerificationState, "Verified", StringComparison.Ordinal))
        {
            var hasCida = !string.IsNullOrWhiteSpace(CidaGrade)
                && !string.Equals(CidaGrade, "Pending", StringComparison.OrdinalIgnoreCase);
            if (hasCida && (VerificationExpiresAt is null || VerificationExpiresAt.Value >= asOf))
            {
                return ContractorVerificationTiers.CidaVerified;
            }
            if (!string.IsNullOrWhiteSpace(BusinessRegNo)
                && !BusinessRegNo.StartsWith("PENDING-", StringComparison.OrdinalIgnoreCase))
            {
                return ContractorVerificationTiers.BusinessVerified;
            }
            return ContractorVerificationTiers.IdentityVerified;
        }

        return ContractorVerificationTiers.None;
    }

    public bool IsCidaExpired(DateOnly asOf)
    {
        if (ContractorVerificationTiers.Normalize(VerificationTier) != ContractorVerificationTiers.CidaVerified)
        {
            return false;
        }
        var cidaExpiry = CidaExpiresAt ?? VerificationExpiresAt;
        return cidaExpiry.HasValue && cidaExpiry.Value < asOf;
    }
}
