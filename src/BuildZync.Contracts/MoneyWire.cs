namespace BuildZync.Contracts;

/// <summary>
/// DESIGN_PROPOSED JSON money transport. MinorUnits is a signed integer string, or null when unpriced.
/// </summary>
public sealed record MoneyWire
{
    public const string ContractMaturity = "DESIGN_PROPOSED";

    public string? MinorUnits { get; init; }
}
