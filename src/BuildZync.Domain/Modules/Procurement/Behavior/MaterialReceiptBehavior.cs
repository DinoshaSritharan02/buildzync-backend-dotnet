namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// In-memory Dev2 GRN attestation contract. Not an EF entity.
/// Canonical persistence remains <see cref="MaterialReceipt"/>.
/// </summary>
public sealed record MaterialReceiptBehavior(
    Guid Id,
    Guid PurchaseOrderId,
    Guid ProjectId,
    Guid GateKeeperSupervisorUserId,
    string GrnNumber,
    DateOnly ReceivedDate,
    string DeliveryNoteNo,
    string VehicleNo,
    ReceiptConditionStatus ConditionStatus,
    GrnReviewStatus ReviewStatus,
    DateTimeOffset CreatedAt,
    IReadOnlyList<MaterialReceiptLineBehavior> Lines,
    string? DiscrepanciesNote = null,
    bool PublishedToOwner = false);
