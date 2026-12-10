using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local attendance workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryAttendanceWorkspace : IAttendanceWorkspace
{
    private readonly ConcurrentDictionary<Guid, WorkforceMember> _members;
    private readonly ConcurrentDictionary<Guid, AttendanceRecord> _attendance;
    private readonly ConcurrentDictionary<Guid, PrivateLabourRate> _labourRates;
    private readonly ConcurrentDictionary<Guid, WorkforceDailyAllocation> _allocations = new();
    private readonly ConcurrentDictionary<Guid, MachineryRental> _machinery = new();

    public InMemoryAttendanceWorkspace()
        : this(
            SyntheticAttendanceFixture.SeedMembers,
            SyntheticAttendanceFixture.SeedAttendance,
            SyntheticAttendanceFixture.SeedLabourRates)
    {
    }

    public InMemoryAttendanceWorkspace(
        IEnumerable<WorkforceMember> members,
        IEnumerable<AttendanceRecord> attendance,
        IEnumerable<PrivateLabourRate>? labourRates = null)
    {
        _members = new ConcurrentDictionary<Guid, WorkforceMember>(
            members.ToDictionary(m => m.Id));
        _attendance = new ConcurrentDictionary<Guid, AttendanceRecord>(
            attendance.ToDictionary(a => a.Id));
        _labourRates = new ConcurrentDictionary<Guid, PrivateLabourRate>(
            (labourRates ?? []).ToDictionary(r => r.WorkforceMemberId));
    }

    public Task<IReadOnlyList<WorkforceMember>> ListWorkforceAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<WorkforceMember> list = _members.Values
            .Where(m => m.OrganisationId == organisationId)
            .OrderBy(m => m.FullName)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<WorkforceMember?> GetWorkforceMemberAsync(
        Guid workforceMemberId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _members.TryGetValue(workforceMemberId, out var member);
        return Task.FromResult(member);
    }

    public Task<IReadOnlyList<AttendanceRecord>> ListAttendanceAsync(
        Guid projectId,
        DateOnly? date,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<AttendanceRecord>>([]);

        IEnumerable<AttendanceRecord> query = _attendance.Values
            .Where(a => a.ProjectId == projectId);

        if (date is DateOnly d)
            query = query.Where(a => a.Date == d);

        IReadOnlyList<AttendanceRecord> list = query
            .OrderBy(a => a.Date)
            .ThenBy(a => a.WorkforceMemberId)
            .ToList();
        return Task.FromResult(list);
    }

    public void SaveAttendance(AttendanceRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _attendance[record.Id] = record;
    }

    public void SaveWorkforceMember(WorkforceMember member)
    {
        ArgumentNullException.ThrowIfNull(member);
        _members[member.Id] = member;
    }

    public Task<IReadOnlyList<PrivateLabourRate>> ListLabourRatesAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PrivateLabourRate> list = _labourRates.Values
            .Where(r => r.OrganisationId == organisationId)
            .ToList();
        return Task.FromResult(list);
    }

    public void SaveLabourRate(PrivateLabourRate rate)
    {
        ArgumentNullException.ThrowIfNull(rate);
        _labourRates[rate.WorkforceMemberId] = rate;
    }

    public Task<IReadOnlyList<WorkforceDailyAllocation>> ListAllocationsAsync(
        Guid projectId,
        DateOnly? date,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IEnumerable<WorkforceDailyAllocation> query = _allocations.Values
            .Where(a => a.ProjectId == projectId);

        if (date is DateOnly d)
            query = query.Where(a => a.DutyDate == d);

        IReadOnlyList<WorkforceDailyAllocation> list = query
            .OrderBy(a => a.DutyDate)
            .ThenBy(a => a.WorkforceMemberId)
            .ToList();
        return Task.FromResult(list);
    }

    public void SaveAllocation(WorkforceDailyAllocation allocation)
    {
        ArgumentNullException.ThrowIfNull(allocation);
        _allocations[allocation.Id] = allocation;
    }

    public Task<IReadOnlyList<MachineryRental>> ListMachineryAsync(
        Guid projectId,
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<MachineryRental> list = _machinery.Values
            .Where(m => m.ProjectId == projectId && m.OrganisationId == organisationId)
            .OrderBy(m => m.StartDate)
            .ThenBy(m => m.EquipmentType)
            .ToList();
        return Task.FromResult(list);
    }

    public void SaveMachinery(MachineryRental rental)
    {
        ArgumentNullException.ThrowIfNull(rental);
        _machinery[rental.Id] = rental;
    }
}
