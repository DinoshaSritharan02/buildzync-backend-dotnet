namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Workforce day allocation receipt (M6-04). Workers remain records only.</summary>
public sealed record WorkforceAllocationDto(
    Guid AllocationId,
    Guid ProjectId,
    Guid WorkforceMemberId,
    Guid? TaskId,
    DateOnly DutyDate,
    string ShiftType,
    Guid AllocatedByUserId,
    DateTimeOffset CreatedAtUtc);
