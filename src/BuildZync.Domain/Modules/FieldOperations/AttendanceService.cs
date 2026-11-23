using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>Auth-independent attendance attestation by assigned Supervisor (M5-01).</summary>
public static class AttendanceService
{
    public static FieldOperationsResult<AttendanceRecord> Record(
        ActorContext actor,
        Guid projectId,
        WorkforceMember member,
        DateOnly date,
        ShiftType shiftType,
        bool isPresent,
        decimal hoursWorked,
        DateTimeOffset createdAt,
        IReadOnlyList<AttendanceRecord> existingForDay,
        Guid? recordId = null)
    {
        var scope = FieldActorScopePolicy.EnsureAssignedSupervisor(actor, projectId);
        if (!scope.IsSuccess)
            return FieldOperationsResult<AttendanceRecord>.Fail(scope.Error!.Code, scope.Error.Message);

        if (!member.IsActive)
        {
            return FieldOperationsResult<AttendanceRecord>.Fail(
                FieldOperationsErrorCode.ValidationFailed,
                $"Workforce member '{member.Id}' is not active.");
        }

        if (hoursWorked is < 0 or > 24)
        {
            return FieldOperationsResult<AttendanceRecord>.Fail(
                FieldOperationsErrorCode.ValidationFailed,
                $"hours_worked {hoursWorked} is outside 0–24.");
        }

        if (!isPresent && hoursWorked != 0)
        {
            return FieldOperationsResult<AttendanceRecord>.Fail(
                FieldOperationsErrorCode.ValidationFailed,
                "Absent attendance must have hours_worked 0.");
        }

        var duplicate = existingForDay.Any(a =>
            a.ProjectId == projectId &&
            a.WorkforceMemberId == member.Id &&
            a.Date == date &&
            a.ShiftType == shiftType);

        if (duplicate)
        {
            return FieldOperationsResult<AttendanceRecord>.Fail(
                FieldOperationsErrorCode.DuplicateAttendance,
                $"Attendance already exists for member '{member.Id}' on {date} ({shiftType}).");
        }

        var record = new AttendanceRecord(
            recordId ?? Guid.NewGuid(),
            projectId,
            member.Id,
            date,
            shiftType,
            isPresent,
            hoursWorked,
            actor.UserId,
            createdAt);

        return FieldOperationsResult<AttendanceRecord>.Ok(record);
    }

    public static int CountPresent(
        Guid projectId,
        DateOnly date,
        IEnumerable<AttendanceRecord> records) =>
        records.Count(r => r.ProjectId == projectId && r.Date == date && r.IsPresent);
}
