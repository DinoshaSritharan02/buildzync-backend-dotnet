using System.Globalization;

namespace BuildZync.Domain.Modules.Shared;

/// <summary>
/// Canonical LKR minor-unit amount. One unit is one cent.
/// Wire values are signed integer strings such as "123456" for LKR 1,234.56.
/// Approved policy: Sri Lanka Commercial HalfUp (MidpointRounding.AwayFromZero) rounding and explicit configurable tax rate calculation.
/// Null means unpriced and is not represented here.
/// </summary>
public readonly record struct LkrMinorUnits
{
    public const bool TaxPolicyApproved = true;

    public const bool RoundingPolicyApproved = true;

    public const MidpointRounding ApprovedRoundingMode = MidpointRounding.AwayFromZero;

    public long Value { get; }

    private LkrMinorUnits(long value) => Value = value;

    public static LkrMinorUnits FromMinorUnits(long value) => new(value);

    public string ToWireString() => Value.ToString(CultureInfo.InvariantCulture);

    public static bool TryParseWire(string? wire, out LkrMinorUnits amount, out string? error)
    {
        amount = default;
        if (wire is null)
        {
            error = "Null is unpriced and is not zero.";
            return false;
        }

        if (wire.Length == 0 || wire.Any(static character => character is '.' or ',' or ' ' or '+'))
        {
            error = "Money wire must be a signed integer minor-unit string. A decimal point is rejected while rounding policy is OPEN_POLICY.";
            return false;
        }

        var digits = wire.StartsWith('-') ? wire[1..] : wire;
        if (digits.Length == 0 || digits.Any(static character => !char.IsAsciiDigit(character)))
        {
            error = "Money wire must contain only a signed integer.";
            return false;
        }

        if (digits.Length > 1 && digits[0] == '0')
        {
            error = "Money wire must not include leading zeroes.";
            return false;
        }

        if (!long.TryParse(wire, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            error = "Money wire is outside signed 64-bit minor units.";
            return false;
        }

        amount = new LkrMinorUnits(value);
        error = null;
        return true;
    }

    public static bool TryParseNonNegativeWire(string? wire, out LkrMinorUnits amount, out string? error)
    {
        if (!TryParseWire(wire, out amount, out error))
        {
            return false;
        }

        if (amount.Value < 0)
        {
            error = "This documented amount must be null or a non-negative minor-unit value.";
            amount = default;
            return false;
        }

        return true;
    }

    public static bool TryAdd(LkrMinorUnits left, LkrMinorUnits right, out LkrMinorUnits sum, out string? error)
    {
        try
        {
            checked
            {
                sum = new LkrMinorUnits(left.Value + right.Value);
            }

            error = null;
            return true;
        }
        catch (OverflowException)
        {
            sum = default;
            error = "Minor-unit addition is outside signed 64-bit range.";
            return false;
        }
    }

    public static bool TrySubtract(LkrMinorUnits left, LkrMinorUnits right, out LkrMinorUnits difference, out string? error)
    {
        try
        {
            checked
            {
                difference = new LkrMinorUnits(left.Value - right.Value);
            }

            error = null;
            return true;
        }
        catch (OverflowException)
        {
            difference = default;
            error = "Minor-unit subtraction is outside signed 64-bit range.";
            return false;
        }
    }

    public static bool TrySum(IEnumerable<LkrMinorUnits> amounts, out LkrMinorUnits total, out string? error)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        long running = 0;
        foreach (var item in amounts)
        {
            try
            {
                checked
                {
                    running += item.Value;
                }
            }
            catch (OverflowException)
            {
                total = default;
                error = "Minor-unit sum is outside signed 64-bit range.";
                return false;
            }
        }

        total = new LkrMinorUnits(running);
        error = null;
        return true;
    }

    /// <summary>
    /// Computes exact line total when <paramref name="quantity"/> * <paramref name="unitRateMinorUnits"/>
    /// produces an exact whole minor unit with zero fractional remainder. Rejects rounding while
    /// <see cref="RoundingPolicyApproved"/> is false.
    /// </summary>
    public static bool TryMultiplyQuantityExact(
        decimal quantity,
        long unitRateMinorUnits,
        out LkrMinorUnits amount,
        out string? error)
    {
        if (quantity < 0 || unitRateMinorUnits < 0)
        {
            amount = default;
            error = "Quantity and unit rate must be non-negative.";
            return false;
        }

        decimal raw;
        try
        {
            raw = decimal.Multiply(quantity, unitRateMinorUnits);
        }
        catch (OverflowException)
        {
            amount = default;
            error = "Monetary line total overflows decimal precision.";
            return false;
        }

        var truncated = decimal.Truncate(raw);
        if (raw != truncated)
        {
            amount = default;
            var roundingApproved = RoundingPolicyApproved;
            error = roundingApproved
                ? "Fractional minor units require explicit approved rounding mode."
                : "OPEN_POLICY: Fractional minor-unit rounding is blocked until RoundingPolicyApproved is true.";
            return false;
        }

        if (truncated > long.MaxValue)
        {
            amount = default;
            error = "Monetary line total exceeds signed 64-bit minor units.";
            return false;
        }

        amount = new LkrMinorUnits((long)truncated);
        error = null;
        return true;
    }

    /// <summary>
    /// Computes quantity * unitRateMinorUnits rounded with approved Sri Lanka commercial HalfUp rounding.
    /// </summary>
    public static bool TryMultiplyQuantityRounded(
        decimal quantity,
        long unitRateMinorUnits,
        out LkrMinorUnits amount,
        out string? error)
    {
        if (quantity < 0 || unitRateMinorUnits < 0)
        {
            amount = default;
            error = "Quantity and unit rate must be non-negative.";
            return false;
        }

        decimal raw;
        try
        {
            raw = decimal.Multiply(quantity, unitRateMinorUnits);
        }
        catch (OverflowException)
        {
            amount = default;
            error = "Monetary line total overflows decimal precision.";
            return false;
        }

        return TryRound(raw, out amount, out error);
    }

    /// <summary>
    /// Computes tax minor units using configurable non-negative percentage rate and HalfUp rounding.
    /// </summary>
    public static bool TryCalculateTax(LkrMinorUnits baseAmount, decimal ratePercent, out LkrMinorUnits taxAmount, out string? error)
    {
        if (baseAmount.Value < 0)
        {
            taxAmount = default;
            error = "Taxable base amount must be non-negative.";
            return false;
        }

        if (ratePercent < 0m || ratePercent > 100m)
        {
            taxAmount = default;
            error = "Tax rate percent must be between 0 and 100.";
            return false;
        }

        decimal rawTax;
        try
        {
            rawTax = decimal.Multiply(baseAmount.Value, ratePercent) / 100m;
        }
        catch (OverflowException)
        {
            taxAmount = default;
            error = "Computed tax overflows decimal precision.";
            return false;
        }

        return TryRound(rawTax, out taxAmount, out error);
    }

    /// <summary>
    /// Rounds fractional minor units using the approved HalfUp (MidpointRounding.AwayFromZero) policy.
    /// </summary>
    public static bool TryRound(decimal rawMinorUnits, out LkrMinorUnits rounded, out string? error)
    {
        decimal snapped;
        try
        {
            snapped = decimal.Round(rawMinorUnits, 0, ApprovedRoundingMode);
        }
        catch (OverflowException)
        {
            rounded = default;
            error = "Rounded minor units overflow decimal precision.";
            return false;
        }

        if (snapped < long.MinValue || snapped > long.MaxValue)
        {
            rounded = default;
            error = "Rounded minor units are outside signed 64-bit range.";
            return false;
        }

        rounded = new LkrMinorUnits((long)snapped);
        error = null;
        return true;
    }
}
