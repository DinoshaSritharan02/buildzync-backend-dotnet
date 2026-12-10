namespace BuildZync.Contracts.Modules.Tender.Proposed;

/// <summary>
/// Approved M2 wire shapes. Routes stay unpublished until the M1 session bearer is mounted.
/// </summary>
public static class TenderContractMaturity
{
    public const string ApprovedUnpublished = "APPROVED_UNPUBLISHED";
}

public sealed record OwnerProjectWriteRequest
{
    public string? Title { get; init; }

    public string? District { get; init; }

    public string? Location { get; init; }

    public string? ProjectType { get; init; }

    public string? BudgetMinorUnits { get; init; }

    public int? RequestedHandoverMonths { get; init; }

    public string? ScopeDescription { get; init; }

    public double? EstimatedAreaSqFt { get; init; }

    public string? FinishTier { get; init; }

    public string? CoverPhotoAsset { get; init; }

    public IReadOnlyList<string>? Attachments { get; init; }

    public string? ProjectId { get; init; }

    public string? OwnerUserId { get; init; }

    public string? TargetStartDate { get; init; }

    public bool? DiscloseBudget { get; init; }
}

public sealed record OwnerProjectDetail(
    string ProjectId,
    string ProjectCode,
    string Title,
    string District,
    string Location,
    string ProjectType,
    string Status,
    int? RequestedHandoverMonths,
    string? BaselineBudgetMinorUnits,
    string RowVersion,
    string ETag,
    string? OwnerRequiredStartDate = null,
    int DraftReadinessPct = 0);

public sealed record ContractorDirectoryQuery
{
    public string? District { get; init; }

    public string? CidaGrade { get; init; }

    public string? Category { get; init; }

    public string? Search { get; init; }

    public string? Specialization { get; init; }

    public bool? SavedOnly { get; init; }

    public bool? FeaturedOnly { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public sealed record ContractorDirectoryCard(
    string OrganisationId,
    string TradingName,
    string CidaGrade,
    string LocationSummary,
    IReadOnlyList<string> ServiceCategories,
    IReadOnlyList<string> ServiceDistricts,
    int ExperienceYears,
    int? OnTimeRatePct,
    decimal? RatingAvg,
    int ReviewCount,
    int CompletedBuildsCount,
    string? Bio,
    string? ThumbnailUrl,
    string? CoverImageUrl,
    string? VerifiedScopeLabel,
    string VerificationState = "Verified",
    bool IsFeaturedOnLanding = false,
    string VerificationTier = "None",
    string? CidaRegNo = null,
    string? CidaSpecialty = null,
    string? CidaExpiresAt = null,
    bool IsCidaActive = false);

public sealed record ContractorDirectoryResponse(
    bool PageApplied,
    IReadOnlyList<ContractorDirectoryCard> Items);

public sealed record TenderIssueRequest
{
    public string? Mode { get; init; }

    public IReadOnlyList<string?>? ContractorOrgIds { get; init; }

    public string? SubmissionDeadline { get; init; }

    public int? SubmissionWindowDays { get; init; }

    public int? AwardWindowDays { get; init; }

    public string? ProjectId { get; init; }

    public string? OwnerUserId { get; init; }

    public bool? DiscloseBudget { get; init; }

    public string? IdempotencyKey { get; init; }
}

public sealed record TenderRoundReceipt(
    string TenderRoundId,
    string ProjectId,
    string Mode,
    string Status,
    bool TargetBudgetDisclosed,
    IReadOnlyList<TenderInvitationItem> Invitations,
    int? SubmissionWindowDays = null,
    int? AwardWindowDays = null,
    string? SubmissionDeadlineAt = null,
    string? AwardClosesAt = null,
    bool HasAgreement = false);

public sealed record TenderInvitationItem(
    string InvitationId,
    string TenderRoundId,
    string ProjectId,
    string OrganisationId,
    string Status,
    string SubmissionDeadline,
    string? SubmittedQuotationId,
    string? Explanation,
    string? ExpiresAt = null,
    string? AwardClosesAt = null,
    int? SubmissionWindowDays = null,
    int? AwardWindowDays = null);

public sealed record TenderDeclineRequest
{
    public string? Explanation { get; init; }

    public string? ReasonCode { get; init; }

    public string? OrganisationId { get; init; }
}

public sealed record TenderAcceptRequest
{
    public string? OrganisationId { get; init; }
}

public sealed record QuotationLineRequest
{
    public string? ItemCode { get; init; }

    public string? Description { get; init; }

    public string? Unit { get; init; }

    public string? Quantity { get; init; }

    public string? RateMinorUnits { get; init; }

    public string? AmountMinorUnits { get; init; }

    public bool IsOptional { get; init; }

    public int SortOrder { get; init; }
}

public sealed record QuotationWriteRequest
{
    public IReadOnlyList<QuotationLineRequest>? BoqLines { get; init; }

    public int? ProposedDurationMonths { get; init; }

    public int? EstimatedDurationDays { get; init; }

    public string? PaymentTermsText { get; init; }

    public int? ValidityDays { get; init; }

    public string? ProposedStartDate { get; init; }

    public string? EstimatedCompletionDate { get; init; }

    public string? OrganisationId { get; init; }

    public string? ProjectId { get; init; }
}

public sealed record QuotationLineDetail(
    string LineId,
    string ItemCode,
    string Description,
    string Unit,
    string Quantity,
    string? RateMinorUnits,
    string? AmountMinorUnits,
    bool IsOptional,
    int SortOrder);

public sealed record QuotationDetail(
    string QuotationId,
    string InvitationId,
    string ProjectId,
    string OrganisationId,
    string Status,
    int VersionNo,
    string? SupersedesQuotationId,
    string TotalBidMinorUnits,
    int ProposedDurationMonths,
    int ValidityDays,
    string ProposedStartDate,
    string EstimatedCompletionDate,
    string? SubmittedAt,
    string SubmittedByUserId,
    string RowVersion,
    string ETag,
    IReadOnlyList<QuotationLineDetail> Lines,
    string? PaymentTermsText = null);

public sealed record ComparedBidDetail(
    string InvitationId,
    string TenderRoundId,
    string OrganisationId,
    string? TradingName,
    string? CidaGrade,
    bool SelectionReady,
    string? QuotationId,
    int? VersionNo,
    string? SubmittedAt,
    string? TotalBidMinorUnits,
    int? ProposedDurationMonths,
    int? ValidityDays,
    bool? HasUnpricedLines,
    IReadOnlyList<QuotationLineDetail> Lines);

public sealed record BidsComparisonResponse(
    string ProjectId,
    string TenderRoundId,
    IReadOnlyList<ComparedBidDetail> Bids,
    bool HasAgreement = false,
    string? SelectedQuotationId = null);
