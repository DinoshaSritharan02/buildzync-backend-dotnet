using BuildZync.Contracts;
using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Application.Identity;

public static class MoneyWireMapper
{
    public static MoneyWire FromStoredMinorUnits(long? storedMinorUnits)
    {
        if (storedMinorUnits is null)
        {
            return new MoneyWire();
        }

        return new MoneyWire
        {
            MinorUnits = LkrMinorUnits.FromMinorUnits(storedMinorUnits.Value).ToWireString()
        };
    }
}
