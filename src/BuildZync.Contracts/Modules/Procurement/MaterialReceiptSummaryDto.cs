namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>GRN receipt summary. Physical attestor is Supervisor; PM resolve is separate.</summary>
public sealed record MaterialReceiptSummaryDto(
    Guid ReceiptId,
    Guid ProjectId,
    Guid PurchaseOrderId,
    string GrnNumber,
    DateOnly ReceivedDate,
    string ConditionStatus,
    string ReviewStatus,
    bool HasQuantityException,
    Guid GateKeeperSupervisorUserId,
    bool PublishedToOwner);
