namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>Supervisor allocation of non-login workforce (DB v3.2 T65).</summary>
public sealed record WorkforceDailyAllocation(
    Guid Id,
    Guid ProjectId,
    Guid WorkforceMemberId,
    Guid? TaskId,
    DateOnly DutyDate,
    ShiftType ShiftType,
    Guid AllocatedBySupervisorId,
    DateTimeOffset CreatedAt);
