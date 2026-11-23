namespace BuildZync.Domain.Modules.Procurement;

/// <summary>DB v3.2 T32 <c>material_receipts.condition_status</c>.</summary>
public enum ReceiptConditionStatus
{
    SoundCondition = 0,
    DamagedRejected = 1,
    ShortDelivery = 2,
    OverDelivery = 3
}
