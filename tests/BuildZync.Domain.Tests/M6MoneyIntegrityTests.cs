using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Domain.Tests;

public class M6MoneyIntegrityTests
{
    [Fact]
    public void Wire_keeps_null_distinct_from_zero_and_rejects_rupee_decimals()
    {
        Assert.False(LkrMinorUnits.TryParseWire(null, out _, out var nullError));
        Assert.Contains("unpriced", nullError, StringComparison.Ordinal);
        Assert.True(LkrMinorUnits.TryParseWire("0", out var zero, out _));
        Assert.Equal(0, zero.Value);
        Assert.False(LkrMinorUnits.TryParseWire("1234.56", out _, out var decimalError));
        Assert.Contains("OPEN_POLICY", decimalError, StringComparison.Ordinal);
        Assert.False(LkrMinorUnits.TryParseWire("1e2", out _, out _));
        Assert.False(LkrMinorUnits.TaxPolicyApproved);
        Assert.False(LkrMinorUnits.RoundingPolicyApproved);
    }

    [Fact]
    public void Addition_uses_checked_minor_units_and_refuses_overflow()
    {
        Assert.True(LkrMinorUnits.TryAdd(
            LkrMinorUnits.FromMinorUnits(34_000_000),
            LkrMinorUnits.FromMinorUnits(100),
            out var sum,
            out var error));
        Assert.Null(error);
        Assert.Equal("34000100", sum.ToWireString());

        Assert.False(LkrMinorUnits.TryAdd(
            LkrMinorUnits.FromMinorUnits(long.MaxValue),
            LkrMinorUnits.FromMinorUnits(1),
            out _,
            out var overflow));
        Assert.Contains("64-bit", overflow, StringComparison.Ordinal);

        Assert.False(LkrMinorUnits.TryAdd(
            LkrMinorUnits.FromMinorUnits(long.MinValue),
            LkrMinorUnits.FromMinorUnits(-1),
            out _,
            out _));
    }
}
