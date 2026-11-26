namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>Supervisor creates a material request against a project task.</summary>
public sealed record MaterialRequestCreateRequest(
    Guid TaskId,
    string MaterialName,
    string Specification,
    string Unit,
    decimal RequestedQty,
    DateOnly NeedByDate);
