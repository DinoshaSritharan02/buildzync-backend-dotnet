namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>
/// M6-04 workforce/machinery/attendance ledger with private labour rates.
/// Workers remain records only — no login accounts.
/// </summary>
public static class WorkforceLedgerService
{
    public const decimal StandardDayHours = 8m;

    public static LedgerResult<object> RejectWorkerAccountProvisioning(Guid? attemptedUserId = null) =>
        LedgerResult<object>.Fail(
            LedgerErrorCode.WorkerAccountDenied,
            attemptedUserId is Guid id
                ? $"Worker account provisioning denied for '{id}'. Workforce members have no BuildZync login."
                : "Worker account provisioning denied. Workforce members have no BuildZync login.");

    public static LedgerResult<PrivateLabourRate> UpsertLabourRate(
        Guid organisationId,
        Guid workforceMemberId,
        long dailyWageMinorUnits)
    {
        if (dailyWageMinorUnits < 0)
        {
            return LedgerResult<PrivateLabourRate>.Fail(
                LedgerErrorCode.ValidationFailed,
                "daily_wage_minor_units cannot be negative.");
        }

        return LedgerResult<PrivateLabourRate>.Ok(
            new PrivateLabourRate(workforceMemberId, organisationId, dailyWageMinorUnits));
    }

    public static LedgerResult<WorkforceDailyAllocation> Allocate(
        Guid projectId,
        Guid workforceMemberId,
        DateOnly dutyDate,
        ShiftType shiftType,
        Guid allocatedBySupervisorId,
        Guid? taskId = null,
        Guid? allocationId = null,
        DateTimeOffset? createdAt = null)
    {
        var allocation = new WorkforceDailyAllocation(
            allocationId ?? Guid.NewGuid(),
            projectId,
            workforceMemberId,
            taskId,
            dutyDate,
            shiftType,
            allocatedBySupervisorId,
            createdAt ?? DateTimeOffset.UtcNow);

        return LedgerResult<WorkforceDailyAllocation>.Ok(allocation);
    }

    public static LedgerResult<ProjectDayLedger> BuildDayLedger(
        Guid projectId,
        Guid organisationId,
        DateOnly ledgerDate,
        IReadOnlyList<WorkforceMember> members,
        IReadOnlyList<AttendanceRecord> attendanceForDay,
        IReadOnlyList<PrivateLabourRate> labourRates,
        IReadOnlyList<MachineryRental> machineryOnSite)
    {
        var membersById = members.Where(m => m.OrganisationId == organisationId)
            .ToDictionary(m => m.Id);
        var ratesByMember = labourRates
            .Where(r => r.OrganisationId == organisationId)
            .ToDictionary(r => r.WorkforceMemberId);

        var workforceLines = new List<WorkforceLedgerLine>();
        long labourTotal = 0;
        decimal hoursTotal = 0;
        var present = 0;

        foreach (var attendance in attendanceForDay.Where(a => a.ProjectId == projectId && a.Date == ledgerDate))
        {
            if (!membersById.TryGetValue(attendance.WorkforceMemberId, out var member))
            {
                return LedgerResult<ProjectDayLedger>.Fail(
                    LedgerErrorCode.ValidationFailed,
                    $"Attendance references unknown workforce member '{attendance.WorkforceMemberId}'.");
            }

            if (!ratesByMember.TryGetValue(member.Id, out var rate))
            {
                return LedgerResult<ProjectDayLedger>.Fail(
                    LedgerErrorCode.MissingLabourRate,
                    $"Missing private labour rate for workforce member '{member.Id}'.");
            }

            long? accrued = null;
            if (attendance.IsPresent)
            {
                present++;
                hoursTotal += attendance.HoursWorked;
                accrued = ComputeWageAccrual(rate.DailyWageMinorUnits, attendance.HoursWorked);
                labourTotal += accrued.Value;
            }

            workforceLines.Add(new WorkforceLedgerLine(
                member.Id,
                member.FullName,
                member.TradeType,
                attendance.HoursWorked,
                attendance.IsPresent,
                rate.DailyWageMinorUnits,
                accrued));
        }

        var machineryLines = new List<MachineryLedgerLine>();
        long machineryTotal = 0;

        foreach (var rental in machineryOnSite.Where(m =>
                     m.ProjectId == projectId &&
                     m.OrganisationId == organisationId &&
                     m.Status == MachineryRentalStatus.ActiveOnSite &&
                     m.StartDate <= ledgerDate &&
                     (m.EndDate is null || m.EndDate >= ledgerDate)))
        {
            if (rental.DailyRateMinorUnits < 0)
            {
                return LedgerResult<ProjectDayLedger>.Fail(
                    LedgerErrorCode.ValidationFailed,
                    $"Machinery '{rental.Id}' has negative daily rate.");
            }

            machineryTotal += rental.DailyRateMinorUnits;
            machineryLines.Add(new MachineryLedgerLine(
                rental.Id,
                rental.EquipmentType,
                BillableDays: 1,
                rental.DailyRateMinorUnits,
                rental.DailyRateMinorUnits));
        }

        var ledger = new ProjectDayLedger(
            projectId,
            organisationId,
            ledgerDate,
            present,
            hoursTotal,
            labourTotal,
            machineryTotal,
            labourTotal + machineryTotal,
            workforceLines,
            machineryLines);

        var validated = ValidateTotals(ledger);
        return validated.IsSuccess
            ? LedgerResult<ProjectDayLedger>.Ok(ledger)
            : LedgerResult<ProjectDayLedger>.Fail(validated.Error!.Code, validated.Error.Message);
    }

    public static LedgerResult<ProjectDayLedger> ValidateTotals(ProjectDayLedger ledger)
    {
        var labourSum = ledger.WorkforceLines.Sum(l => l.AccruedWageMinorUnits ?? 0);
        var machinerySum = ledger.MachineryLines.Sum(l => l.AccruedHireMinorUnits ?? 0);

        if (labourSum != ledger.LabourAccrualMinorUnits ||
            machinerySum != ledger.MachineryAccrualMinorUnits ||
            labourSum + machinerySum != ledger.GrandTotalMinorUnits)
        {
            return LedgerResult<ProjectDayLedger>.Fail(
                LedgerErrorCode.TotalsMismatch,
                "Ledger line accruals do not match header totals.");
        }

        if (ledger.PresentHeadcount != ledger.WorkforceLines.Count(l => l.IsPresent))
        {
            return LedgerResult<ProjectDayLedger>.Fail(
                LedgerErrorCode.TotalsMismatch,
                "Present headcount does not match workforce lines.");
        }

        return LedgerResult<ProjectDayLedger>.Ok(ledger);
    }

    /// <summary>Pro-rate statutory daily wage by hours against an 8-hour standard day.</summary>
    public static long ComputeWageAccrual(long dailyWageMinorUnits, decimal hoursWorked)
    {
        if (hoursWorked <= 0 || dailyWageMinorUnits <= 0)
            return 0;

        var factor = hoursWorked / StandardDayHours;
        return (long)decimal.Round(dailyWageMinorUnits * factor, 0, MidpointRounding.AwayFromZero);
    }
}
