namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Supervisor attests one workforce member on the muster roll.</summary>
public sealed record AttendanceMusterRequest(
    Guid WorkforceMemberId,
    DateOnly Date,
    string ShiftType,
    bool IsPresent,
    decimal HoursWorked);
