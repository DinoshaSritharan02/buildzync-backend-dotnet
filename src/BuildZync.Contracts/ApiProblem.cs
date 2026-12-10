namespace BuildZync.Contracts;

/// <summary>
/// Provisional RFC 9457 problem shape. The type URI and per-route schemas are not frozen.
/// </summary>
public sealed record ApiProblem
{
    public const string MediaType = "application/problem+json";

    public const string ContractMaturity = "PROVISIONAL";

    public string Type { get; init; } = "about:blank";

    public required string Title { get; init; }

    public required int Status { get; init; }

    public required string Code { get; init; }

    public string? Detail { get; init; }

    public required string TraceId { get; init; }
}
