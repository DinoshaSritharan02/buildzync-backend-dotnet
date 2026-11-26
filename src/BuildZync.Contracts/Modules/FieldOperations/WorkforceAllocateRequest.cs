namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Supervisor/PM day allocation for a non-login workforce member (M6-04).</summary>
public sealed record WorkforceAllocateRequest(
    Guid WorkforceMemberId,
    DateOnly DutyDate,
    string ShiftType,
    Guid? TaskId = null);
