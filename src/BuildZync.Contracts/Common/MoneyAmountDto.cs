namespace BuildZync.Contracts.Common;

/// <summary>
/// DESIGN_PROPOSED LKR money wire shape (API v2.4 / DB v3.2).
/// <see cref="AmountMinorUnits"/> is a decimal string of cents, e.g. "34000000" = LKR 340,000.00.
/// Null on BOQ lines means unpriced; "0" means deliberate zero. Not frozen finance policy.
/// </summary>
public sealed record MoneyAmountDto(string Currency, string AmountMinorUnits)
{
    public static MoneyAmountDto Lkr(long minorUnits) =>
        new("LKR", minorUnits.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
