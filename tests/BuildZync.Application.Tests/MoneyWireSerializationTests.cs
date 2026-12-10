using BuildZync.Application.Identity;
using BuildZync.Contracts;
using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Application.Tests;

public class MoneyWireSerializationTests
{
    [Fact]
    public void Stored_minor_units_serialize_as_integer_strings_and_keep_null_unpriced()
    {
        var unpriced = MoneyWireMapper.FromStoredMinorUnits(null);
        var zero = MoneyWireMapper.FromStoredMinorUnits(0);
        var priced = MoneyWireMapper.FromStoredMinorUnits(34_000_000);
        var credit = MoneyWireMapper.FromStoredMinorUnits(-1);
        var maximum = MoneyWireMapper.FromStoredMinorUnits(long.MaxValue);

        Assert.Null(unpriced.MinorUnits);
        Assert.Equal("0", zero.MinorUnits);
        Assert.Equal("34000000", priced.MinorUnits);
        Assert.Equal("-1", credit.MinorUnits);
        Assert.Equal("9223372036854775807", maximum.MinorUnits);
        Assert.Equal("DESIGN_PROPOSED", MoneyWire.ContractMaturity);
        Assert.Null(typeof(MoneyWire).GetProperty("Currency"));
        Assert.True(LkrMinorUnits.TryParseWire(priced.MinorUnits, out var parsed, out var error));
        Assert.Null(error);
        Assert.Equal(34_000_000, parsed.Value);
    }
}
