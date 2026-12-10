namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Attendance attestation row (workforce are records only — no login ids).</summary>
public sealed record AttendanceRecordDto(
    Guid AttendanceId,
    Guid ProjectId,
    Guid WorkforceMemberId,
    string MemberFullName,
    string TradeType,
    DateOnly Date,
    string ShiftType,
    bool IsPresent,
    decimal HoursWorked,
    Guid SupervisorUserId,
    DateTimeOffset CreatedAt);
