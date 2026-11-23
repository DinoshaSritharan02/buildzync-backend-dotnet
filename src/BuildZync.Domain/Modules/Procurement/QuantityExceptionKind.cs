namespace BuildZync.Domain.Modules.Procurement;

public enum QuantityExceptionKind
{
    None = 0,
    ShortCount = 1,
    OverCount = 2,
    DamagedOrRejected = 3
}
