using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.Abstractions;

/// <summary>Attendance + workforce registry port for Active Project HTTP (synthetic or later persistence).</summary>
public interface IAttendanceWorkspace
{
    Task<IReadOnlyList<WorkforceMember>> ListWorkforceAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default);

    Task<WorkforceMember?> GetWorkforceMemberAsync(
        Guid workforceMemberId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AttendanceRecord>> ListAttendanceAsync(
        Guid projectId,
        DateOnly? date,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void SaveAttendance(AttendanceRecord record);

    void SaveWorkforceMember(WorkforceMember member);

    Task<IReadOnlyList<PrivateLabourRate>> ListLabourRatesAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default);

    void SaveLabourRate(PrivateLabourRate rate);

    Task<IReadOnlyList<WorkforceDailyAllocation>> ListAllocationsAsync(
        Guid projectId,
        DateOnly? date,
        CancellationToken cancellationToken = default);

    void SaveAllocation(WorkforceDailyAllocation allocation);

    Task<IReadOnlyList<MachineryRental>> ListMachineryAsync(
        Guid projectId,
        Guid organisationId,
        CancellationToken cancellationToken = default);

    void SaveMachinery(MachineryRental rental);
}
