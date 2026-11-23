namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>Provisional material request summary. Suppliers are external records only.</summary>
public sealed record MaterialRequestSummaryDto(
    Guid MaterialRequestId,
    Guid ProjectId,
    string ItemName,
    decimal Quantity,
    string Unit,
    string Status);
