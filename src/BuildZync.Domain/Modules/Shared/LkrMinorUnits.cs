using System.Globalization;

namespace BuildZync.Domain.Modules.Shared;

/// <summary>
/// Proposed LKR minor-unit amount. One unit is one cent.
/// Wire values are signed integer strings such as "123456" for LKR 1,234.56.
/// Tax, rounding and backfill remain OPEN_POLICY. Null means unpriced and is not represented here.
/// </summary>
public readonly record struct LkrMinorUnits
{
    public const bool TaxPolicyApproved = false;

    public const bool RoundingPolicyApproved = false;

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
}
