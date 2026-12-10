using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Domain.Tests;

/// <summary>M5-01 — daily log draft/submit + attendance; Auth-independent; no worker login.</summary>
public class DailySiteReportServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid SupervisorId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OtherSupervisorId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid WorkerRecordId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly DateOnly Today = new(2026, 11, 19);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Assigned_Supervisor_Can_Draft_Update_And_Submit_With_Matching_Attendance()
    {
        var actor = AssignedSupervisor();
        var draft = DailySiteReportService.CreateDraft(
            actor, ProjectId, Today, WeatherCondition.SunnyClear, Now).Value!;

        var updated = DailySiteReportService.UpdateDraft(
            actor, draft, "Excavation and formwork", labourHeadcount: 2).Value!;

        var member = ActiveWorker();
        var attendance = new List<AttendanceRecord>();
        var a1 = AttendanceService.Record(
            actor, ProjectId, member, Today, ShiftType.Day, true, 8m, Now, attendance).Value!;
        attendance.Add(a1);

        var member2 = member with { Id = Guid.Parse("66666666-6666-4666-8666-666666666666") };
        var a2 = AttendanceService.Record(
            actor, ProjectId, member2, Today, ShiftType.Day, true, 8m, Now, attendance).Value!;
        attendance.Add(a2);

        var submitted = DailySiteReportService.Submit(actor, updated, Now.AddHours(1), attendance);

        Assert.True(submitted.IsSuccess);
        Assert.Equal(DailyReportStatus.Submitted, submitted.Value!.Status);
        Assert.NotNull(submitted.Value.SubmittedAt);
    }

    [Fact]
    public void Unassigned_Supervisor_Cannot_Create_Draft()
    {
        var actor = new ActorContext(
            SupervisorId, ActorRole.SiteSupervisor, OrgId, AssignedProjectIds: [], MfaVerified: false);

        var result = DailySiteReportService.CreateDraft(
            actor, ProjectId, Today, WeatherCondition.PartlyCloudy, Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.ActorNotInScope, result.Error!.Code);
    }

    [Fact]
    public void Submit_Without_Summary_Fails_Validation()
    {
        var actor = AssignedSupervisor();
        var draft = DailySiteReportService.CreateDraft(
            actor, ProjectId, Today, WeatherCondition.SunnyClear, Now).Value!;

        var result = DailySiteReportService.Submit(actor, draft, Now, attendanceForDay: [], requireHeadcountMatch: false);

        Assert.False(result.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.ValidationFailed, result.Error!.Code);
    }

    [Fact]
    public void Submit_Headcount_Mismatch_Is_Rejected()
    {
        var actor = AssignedSupervisor();
        var draft = DailySiteReportService.CreateDraft(
            actor, ProjectId, Today, WeatherCondition.SunnyClear, Now).Value!;
        var updated = DailySiteReportService.UpdateDraft(
            actor, draft, "Works", labourHeadcount: 3).Value!;

        var result = DailySiteReportService.Submit(actor, updated, Now, attendanceForDay: []);

        Assert.False(result.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.HeadcountMismatch, result.Error!.Code);
    }

    [Fact]
    public void Submitted_Report_Cannot_Be_Updated()
    {
        var actor = AssignedSupervisor();
        var draft = DailySiteReportService.CreateDraft(
            actor, ProjectId, Today, WeatherCondition.SunnyClear, Now).Value!;
        var ready = DailySiteReportService.UpdateDraft(actor, draft, "Works", 0).Value!;
        var submitted = DailySiteReportService.Submit(
            actor, ready, Now, attendanceForDay: [], requireHeadcountMatch: true).Value!;

        var update = DailySiteReportService.UpdateDraft(actor, submitted, "Changed", 0);

        Assert.False(update.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.InvalidReportState, update.Error!.Code);
    }

    [Fact]
    public void Other_Supervisor_Cannot_Edit_Foreign_Draft()
    {
        var author = AssignedSupervisor();
        var draft = DailySiteReportService.CreateDraft(
            author, ProjectId, Today, WeatherCondition.SunnyClear, Now).Value!;

        var other = new ActorContext(
            OtherSupervisorId, ActorRole.SiteSupervisor, OrgId, [ProjectId], false);

        var result = DailySiteReportService.UpdateDraft(other, draft, "Hijack", 1);

        Assert.False(result.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.ActorNotInScope, result.Error!.Code);
    }

    [Fact]
    public void Duplicate_Attendance_Is_Rejected()
    {
        var actor = AssignedSupervisor();
        var member = ActiveWorker();
        var first = AttendanceService.Record(
            actor, ProjectId, member, Today, ShiftType.Day, true, 8m, Now, []).Value!;

        var second = AttendanceService.Record(
            actor, ProjectId, member, Today, ShiftType.Day, true, 8m, Now, [first]);

        Assert.False(second.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.DuplicateAttendance, second.Error!.Code);
    }

    [Fact]
    public void Worker_Self_Service_Is_Denied()
    {
        var denied = FieldActorScopePolicy.RejectWorkerSelfService(WorkerRecordId);

        Assert.False(denied.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.WorkerSelfServiceDenied, denied.Error!.Code);
    }

    [Fact]
    public void Workforce_Member_Has_No_Login_UserId()
    {
        var member = ActiveWorker();
        Assert.Null(typeof(WorkforceMember).GetProperty("UserId"));
        Assert.Equal(WorkerRecordId, member.Id);
    }

    [Fact]
    public void Pm_Cannot_Author_Daily_Log()
    {
        var pm = new ActorContext(
            Guid.NewGuid(), ActorRole.ContractorPm, OrgId, [ProjectId], false);

        var result = DailySiteReportService.CreateDraft(
            pm, ProjectId, Today, WeatherCondition.SunnyClear, Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.ActorNotInScope, result.Error!.Code);
    }

    private static ActorContext AssignedSupervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor, OrgId, [ProjectId], false);

    private static WorkforceMember ActiveWorker() =>
        new(WorkerRecordId, OrgId, "Kamal Perera", "Mason", IsActive: true);
}
