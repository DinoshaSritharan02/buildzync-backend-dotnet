namespace BuildZync.Domain.Modules.Tender.Quotations;

public static class QuotationStatuses
{
    public const string Draft = "Draft";

    public const string Submitted = "Submitted";
}

public static class QuotationFailures
{
    public const string Unauthenticated = "unauthenticated";

    public const string WrongRole = "wrong-role";

    public const string NotFound = "not-found";

    public const string ClientOrganisationRejected = "client-organisation-rejected";

    public const string ClientProjectRejected = "client-project-rejected";

    public const string InvalidMetadata = "invalid-metadata";

    public const string InvalidMoney = "invalid-money";

    public const string Immutable = "immutable";

    public const string StaleVersion = "stale-version";

    public const string IdConflict = "id-conflict";

    public const string InvalidTransition = "invalid-transition";

    public const string DraftOpen = "draft-open";
}

/// <summary>
/// Internal result. Failure carries no quotation header and no BOQ lines.
/// </summary>
public sealed record QuotationOutcome(
    bool Succeeded,
    string? Failure,
    string Message,
    Quotation? Quotation,
    IReadOnlyList<QuotationLineItem>? Lines,
    IReadOnlyList<Quotation>? History)
{
    public static QuotationOutcome Ready(Quotation quotation, IReadOnlyList<QuotationLineItem> lines) =>
        new(true, null, "Quotation recorded.", quotation, lines, null);

    public static QuotationOutcome Versions(IReadOnlyList<Quotation> history) =>
        new(true, null, "Quotation versions recorded.", null, null, history);

    public static QuotationOutcome Fail(string failure, string message) =>
        new(false, failure, message, null, null, null);
}

public sealed record QuotationLineInput(
    string? ItemCode,
    string? Description,
    string? Unit,
    string? Quantity,
    string? RateMinorUnits,
    string? AmountMinorUnits,
    bool IsOptional,
    int SortOrder);

public sealed record QuotationDraftInput(
    string? InvitationId,
    string? ClientOrganisationId,
    string? ClientProjectId,
    int? ProposedDurationMonths,
    string? PaymentTermsText,
    int? ValidityDays,
    DateOnly? ProposedStartDate,
    DateOnly? EstimatedCompletionDate,
    IReadOnlyList<QuotationLineInput>? Lines);

public interface IQuotationIdGenerator
{
    string NewQuotationId();

    string NewLineId();

    string NewQuotationRef();
}

/// <summary>
/// Opaque ids. A display reference such as QTE-APX-2026-88 is not an approved format.
/// </summary>
public sealed class GuidQuotationIdGenerator : IQuotationIdGenerator
{
    public string NewQuotationId() => "qte_" + Guid.NewGuid().ToString("N");

    public string NewLineId() => "qli_" + Guid.NewGuid().ToString("N");

    public string NewQuotationRef() => "qref_" + Guid.NewGuid().ToString("N");
}
