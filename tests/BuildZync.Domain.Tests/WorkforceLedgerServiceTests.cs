using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Domain.Tests;

/// <summary>M6-04 — workforce/machinery/attendance ledger; private rates; no worker login.</summary>
public class WorkforceLedgerServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid SupervisorId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid WorkerId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Worker2Id = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid MachineryId = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid SupplierId = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly DateOnly Today = new(2026, 11, 19);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Worker_Account_Provisioning_Is_Denied()
    {
        var denied = WorkforceLedgerService.RejectWorkerAccountProvisioning(WorkerId);

        Assert.False(denied.IsSuccess);
        Assert.Equal(LedgerErrorCode.WorkerAccountDenied, denied.Error!.Code);
        Assert.Null(typeof(WorkforceMember).GetProperty("UserId"));
    }

    [Fact]
    public void UpsertLabourRate_Rejects_Negative_Wage()
    {
        var result = WorkforceLedgerService.UpsertLabourRate(OrgId, WorkerId, -1);

        Assert.False(result.IsSuccess);
        Assert.Equal(LedgerErrorCode.ValidationFailed, result.Error!.Code);
    }

    [Fact]
    public void BuildDayLedger_Accrues_ProRated_Wages_And_Machinery_Hire()
    {
        var members = new[]
        {
            new WorkforceMember(WorkerId, OrgId, "Kamal Perera", "Mason", true),
            new WorkforceMember(Worker2Id, OrgId, "Nimal Silva", "Labourer", true)
        };
        var rates = new[]
        {
            new PrivateLabourRate(WorkerId, OrgId, 8_000_00),
            new PrivateLabourRate(Worker2Id, OrgId, 4_000_00)
        };
        var attendance = new[]
        {
            new AttendanceRecord(
                Guid.NewGuid(), ProjectId, WorkerId, Today, ShiftType.Day,
                true, 8m, SupervisorId, Now),
            new AttendanceRecord(
                Guid.NewGuid(), ProjectId, Worker2Id, Today, ShiftType.Day,
                true, 4m, SupervisorId, Now)
        };
        var machinery = new[]
        {
            new MachineryRental(
                MachineryId, ProjectId, OrgId, "Excavator 20T", SupplierId,
                Today.AddDays(-1), null, 25_000_00, OperatorIncluded: true,
                MachineryRentalStatus.ActiveOnSite)
        };

        var result = WorkforceLedgerService.BuildDayLedger(
            ProjectId, OrgId, Today, members, attendance, rates, machinery);

        Assert.True(result.IsSuccess);
        var ledger = result.Value!;
        Assert.Equal(2, ledger.PresentHeadcount);
        Assert.Equal(12m, ledger.TotalHoursWorked);
        // Full day: 800000; half day: 200000
        Assert.Equal(1_000_000, ledger.LabourAccrualMinorUnits);
        Assert.Equal(25_000_00, ledger.MachineryAccrualMinorUnits);
        Assert.Equal(1_000_000 + 25_000_00, ledger.GrandTotalMinorUnits);
        Assert.Equal(8_000_00, ledger.WorkforceLines.Single(l => l.WorkforceMemberId == WorkerId).DailyWageMinorUnits);
    }

    [Fact]
    public void BuildDayLedger_Absent_Worker_Does_Not_Accrue_Wage()
    {
        var members = new[] { new WorkforceMember(WorkerId, OrgId, "Kamal", "Mason", true) };
        var rates = new[] { new PrivateLabourRate(WorkerId, OrgId, 8_000_00) };
        var attendance = new[]
        {
            new AttendanceRecord(
                Guid.NewGuid(), ProjectId, WorkerId, Today, ShiftType.Day,
                false, 0m, SupervisorId, Now)
        };

        var result = WorkforceLedgerService.BuildDayLedger(
            ProjectId, OrgId, Today, members, attendance, rates, []);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value!.PresentHeadcount);
        Assert.Equal(0, result.Value.LabourAccrualMinorUnits);
        Assert.Null(result.Value.WorkforceLines[0].AccruedWageMinorUnits);
    }

    [Fact]
    public void BuildDayLedger_Fails_When_Labour_Rate_Missing()
    {
        var members = new[] { new WorkforceMember(WorkerId, OrgId, "Kamal", "Mason", true) };
        var attendance = new[]
        {
            new AttendanceRecord(
                Guid.NewGuid(), ProjectId, WorkerId, Today, ShiftType.Day,
                true, 8m, SupervisorId, Now)
        };

        var result = WorkforceLedgerService.BuildDayLedger(
            ProjectId, OrgId, Today, members, attendance, labourRates: [], machineryOnSite: []);

        Assert.False(result.IsSuccess);
        Assert.Equal(LedgerErrorCode.MissingLabourRate, result.Error!.Code);
    }

    [Fact]
    public void ValidateTotals_Detects_Header_Mismatch()
    {
        var broken = new ProjectDayLedger(
            ProjectId, OrgId, Today,
            PresentHeadcount: 1,
            TotalHoursWorked: 8m,
            LabourAccrualMinorUnits: 999,
            MachineryAccrualMinorUnits: 0,
            GrandTotalMinorUnits: 999,
            WorkforceLines:
            [
                new WorkforceLedgerLine(WorkerId, "Kamal", "Mason", 8m, true, 800_000, 800_000)
            ],
            MachineryLines: []);

        var result = WorkforceLedgerService.ValidateTotals(broken);

        Assert.False(result.IsSuccess);
        Assert.Equal(LedgerErrorCode.TotalsMismatch, result.Error!.Code);
    }

    [Fact]
    public void ComputeWageAccrual_ProRates_Against_Eight_Hour_Day()
    {
        Assert.Equal(400_000, WorkforceLedgerService.ComputeWageAccrual(800_000, 4m));
        Assert.Equal(800_000, WorkforceLedgerService.ComputeWageAccrual(800_000, 8m));
        Assert.Equal(0, WorkforceLedgerService.ComputeWageAccrual(800_000, 0m));
    }

    [Fact]
    public void Allocate_Creates_Workforce_Daily_Allocation()
    {
        var result = WorkforceLedgerService.Allocate(
            ProjectId, WorkerId, Today, ShiftType.Night, SupervisorId, taskId: null);

        Assert.True(result.IsSuccess);
        Assert.Equal(ShiftType.Night, result.Value!.ShiftType);
        Assert.Equal(SupervisorId, result.Value.AllocatedBySupervisorId);
    }

    [Fact]
    public void Demobilised_Machinery_Is_Excluded_From_Day_Ledger()
    {
        var members = new[] { new WorkforceMember(WorkerId, OrgId, "Kamal", "Mason", true) };
        var rates = new[] { new PrivateLabourRate(WorkerId, OrgId, 8_000_00) };
        var attendance = new[]
        {
            new AttendanceRecord(
                Guid.NewGuid(), ProjectId, WorkerId, Today, ShiftType.Day,
                true, 8m, SupervisorId, Now)
        };
        var machinery = new[]
        {
            new MachineryRental(
                MachineryId, ProjectId, OrgId, "Excavator", SupplierId,
                Today, Today, 25_000_00, false, MachineryRentalStatus.Demobilised)
        };

        var result = WorkforceLedgerService.BuildDayLedger(
            ProjectId, OrgId, Today, members, attendance, rates, machinery);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value!.MachineryLines);
        Assert.Equal(0, result.Value.MachineryAccrualMinorUnits);
    }
}
