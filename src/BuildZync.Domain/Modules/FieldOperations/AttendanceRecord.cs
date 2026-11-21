namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>Daily attendance attested by assigned Supervisor (DB v3.2 T25).</summary>
public sealed record AttendanceRecord(
    Guid Id,
    Guid ProjectId,
    Guid WorkforceMemberId,
    DateOnly Date,
    ShiftType ShiftType,
    bool IsPresent,
    decimal HoursWorked,
    Guid SupervisorUserId,
    DateTimeOffset CreatedAt,
    string? CorrectionReason = null);
