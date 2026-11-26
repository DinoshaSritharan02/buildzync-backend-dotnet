namespace BuildZync.Domain.Modules.Tender.Comparison;

public static class ComparisonFailures
{
    public const string Unauthenticated = "unauthenticated";

    public const string WrongRole = "wrong-role";

    public const string NotOwner = "not-owner";

    public const string ClientOwnerRejected = "client-owner-rejected";

    public const string NotFound = "not-found";
}

/// <summary>
/// Read-only comparison row. A null quotation means the firm has no submitted version.
/// SelectionReady records that a submitted version is present. It does not award the firm.
/// </summary>
public sealed record ComparedBid(
    string InvitationId,
    string TenderRoundId,
    string OrganisationId,
    string? TradingName,
    string? CidaGrade,
    bool SelectionReady,
    string? QuotationId,
    int? VersionNo,
    DateTimeOffset? SubmittedAt,
    string? SubmittedByUserId,
    long? TotalBidMinorUnits,
    int? ProposedDurationMonths,
    int? ValidityDays,
    bool? HasUnpricedLines,
    bool? StoredTotalMatchesPricedLines,
    IReadOnlyList<ComparedLine> Lines);

public sealed record ComparedLine(
    string LineId,
    string ItemCode,
    string Description,
    string Unit,
    decimal Quantity,
    long? RateMinorUnits,
    long? AmountMinorUnits,
    bool IsOptional,
    int SortOrder);

public sealed record OwnerComparisonOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    string? ProjectId,
    IReadOnlyList<ComparedBid>? Bids)
{
    public static OwnerComparisonOutcome Ready(string projectId, IReadOnlyList<ComparedBid> bids) =>
        new(true, null, "Submitted quotations recorded.", projectId, bids);

    public static OwnerComparisonOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null);
}

/// <summary>
/// One submitted quotation visible to its project owner. Drafts are not returned.
/// </summary>
public sealed record OwnerQuotationDetailOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    string? ProjectId,
    ComparedBid? Detail)
{
    public static OwnerQuotationDetailOutcome Ready(string projectId, ComparedBid detail) =>
        new(true, null, "Submitted quotation recorded.", projectId, detail);

    public static OwnerQuotationDetailOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null);
}
