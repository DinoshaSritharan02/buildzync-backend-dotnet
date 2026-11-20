namespace BuildZync.Domain.Modules.Procurement;

public class MaterialReceipt
{
    public required string Id { get; set; }

    public required string PoId { get; set; }

    public required string ProjectId { get; set; }

    public required string GateKeeperUserId { get; set; }

    public required string GrnNumber { get; set; }

    public DateOnly ReceivedDate { get; set; }

    public required string DeliveryNoteNo { get; set; }

    public required string VehicleNo { get; set; }

    public required string ItemsReceived { get; set; }

    public required string ConditionStatus { get; set; }

    public required string DeliverySlipPhotoUrl { get; set; }

    public string? DiscrepanciesNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string ReviewStatus { get; set; } = "Submitted";

    public bool PublishedToOwner { get; set; } = false;

    public string? ReviewedByPmUserId { get; set; }
}
