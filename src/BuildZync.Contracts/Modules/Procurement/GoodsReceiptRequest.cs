namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>Supervisor physical GRN attestation (PM cannot impersonate gate receipt).</summary>
public sealed record GoodsReceiptRequest(
    string GrnNumber,
    DateOnly ReceivedDate,
    string DeliveryNoteNo,
    string VehicleNo,
    IReadOnlyList<GoodsReceiptLineRequest> Lines,
    string? DiscrepanciesNote = null);
