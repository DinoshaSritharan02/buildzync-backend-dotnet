namespace BuildZync.Domain.Modules.Commercial;

public class ContractAdjustmentEntry
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string AgreementId { get; set; }

    public required string SourceType { get; set; }

    public required string SourceId { get; set; }

    public long AmountMinorUnits { get; set; }

    public required string PostedByUserId { get; set; }

    public string? ApprovedByOwnerUserId { get; set; }

    public string? ReversesEntryId { get; set; }

    public DateTimeOffset PostedAt { get; set; }
}
