using BuildZync.Application.Identity;
using BuildZync.Contracts;

namespace BuildZync.Application.Features.TenderApi;

/// <summary>
/// Maps internal failure codes to the existing provisional problem shape.
/// The domain message is never copied onto the wire.
/// </summary>
public static class TenderProblemMapper
{
    public static ApiProblem FromFailure(string? failure, string traceId, string? detail = null)
    {
        var code = string.IsNullOrWhiteSpace(failure) ? "unavailable" : failure.Trim();
        var (status, wireCode, title) = Describe(code);
        return new ApiProblem
        {
            Title = title,
            Status = status,
            Code = wireCode,
            Detail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim(),
            TraceId = string.IsNullOrWhiteSpace(traceId) ? "unassigned" : traceId.Trim()
        };
    }

    private static (int Status, string Code, string Title) Describe(string failure) => failure switch
    {
        "unauthenticated" => (401, "unauthenticated", "Unauthorized"),
        "wrong-role" => (403, "wrong-role", "Forbidden"),
        "not-found" or "not-owner" or "firm-not-found" or "foreign-document" or "not-available" => (404, "not-found", "Not Found"),
        "stale-version" => (412, "stale-version", "Precondition Failed"),
        "id-conflict" or "duplicate-firm" or "immutable" or "invalid-transition" or "not-draft"
            or "transition-rejected" or "draft-open" or "firm-ineligible" or "stale-response"
            => (409, failure, "Conflict"),
        "client-project-id-rejected" or "client-owner-rejected" or "client-organisation-rejected"
            or "client-project-rejected" or "invalid-metadata" or "invalid-money" or "empty-edit"
            or "firm-count-rejected" or "budget-unsupported" or "duration-unsupported"
            or "duration-unit-unsupported" or "idempotency-unsupported" or "reason-code-unsupported"
            or "pagination-unsupported" or "precondition-required" or "precondition-malformed"
            or "tender-id-required" or "field-not-persisted" or "search-unsupported"
            => (400, failure, "Bad Request"),
        _ => (500, "unavailable", "Unavailable")
    };
}

public static class TenderPreconditions
{
    public static string StrongETag(long rowVersion) => $"\"{rowVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"";

    public static TenderPrecondition ParseIfMatch(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return TenderPrecondition.Rejected("precondition-required");
        }

        var token = header.Trim();
        if (token.Length < 3 || token[0] != '"' || token[^1] != '"')
        {
            return TenderPrecondition.Rejected("precondition-malformed");
        }

        var digits = token[1..^1];
        if (digits.Length == 0
            || digits.Any(character => !char.IsAsciiDigit(character))
            || !long.TryParse(digits, System.Globalization.CultureInfo.InvariantCulture, out var version)
            || version < 1)
        {
            return TenderPrecondition.Rejected("precondition-malformed");
        }

        return TenderPrecondition.Accepted(version);
    }
}

public sealed record TenderPrecondition(bool Succeeded, string? Failure, long RowVersion)
{
    public static TenderPrecondition Accepted(long rowVersion) => new(true, null, rowVersion);

    public static TenderPrecondition Rejected(string failure) => new(false, failure, 0);
}

/// <summary>
/// Session organisation and client-supplied identifiers are not ownership proof.
/// </summary>
public static class TenderActorRules
{
    public const bool TrustActorOrganisationId = false;

    public static bool IsAuthenticated(ActorContext? actor) =>
        actor is not null && !string.IsNullOrWhiteSpace(actor.UserId);
}
