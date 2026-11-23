namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// In-memory Dev2 material-request lifecycle contract. Not an EF entity.
/// Canonical persistence remains <see cref="MaterialRequest"/>.
/// </summary>
public sealed record MaterialRequestBehavior(
    Guid Id,
    Guid ProjectId,
    Guid TaskId,
    Guid RequestedByUserId,
    string MaterialName,
    string Specification,
    string Unit,
    decimal RequestedQty,
    DateOnly NeedByDate,
    MaterialRequestStatus Status,
    DateTimeOffset CreatedAt,
    Guid? ReviewedByPmUserId = null,
    string? RejectionReason = null);
