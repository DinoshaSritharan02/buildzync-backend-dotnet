namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Supervisor morning check-in for one workforce member (Day shift present).</summary>
public sealed record AttendanceCheckInRequest(
    Guid WorkforceMemberId,
    DateOnly Date,
    decimal HoursWorked = 8m);
