using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.Staffing;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local staffing workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryStaffingWorkspace : IStaffingWorkspace
{
    private readonly ConcurrentDictionary<Guid, StaffAssignment> _assignments;
    private readonly ConcurrentDictionary<Guid, StaffInvitation> _invitations;

    public InMemoryStaffingWorkspace()
        : this(SyntheticStaffingFixture.SeedAssignments, SyntheticStaffingFixture.SeedInvitations)
    {
    }

    public InMemoryStaffingWorkspace(
        IEnumerable<StaffAssignment> seed,
        IEnumerable<StaffInvitation>? invitations = null)
    {
        _assignments = new ConcurrentDictionary<Guid, StaffAssignment>(
            seed.ToDictionary(a => a.Id));
        _invitations = new ConcurrentDictionary<Guid, StaffInvitation>(
            (invitations ?? []).ToDictionary(i => i.Id));
    }

    public Task<IReadOnlyList<StaffAssignment>> ListAssignmentsAsync(
        Guid organisationId,
        Guid? projectId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<StaffAssignment> list = _assignments.Values
            .Where(a => a.OrganisationId == organisationId)
            .Where(a => projectId is null || a.ProjectId == projectId)
            .OrderByDescending(a => a.AssignedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<StaffAssignment?> GetAssignmentAsync(
        Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _assignments.TryGetValue(assignmentId, out var assignment);
        return Task.FromResult(assignment);
    }

    public void SaveAssignment(StaffAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        _assignments[assignment.Id] = assignment;
    }

    public Task<IReadOnlyList<StaffInvitation>> ListInvitationsAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<StaffInvitation> list = _invitations.Values
            .Where(i => i.OrganisationId == organisationId)
            .OrderByDescending(i => i.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<StaffInvitation?> GetInvitationAsync(
        Guid invitationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _invitations.TryGetValue(invitationId, out var invitation);
        return Task.FromResult(invitation);
    }

    public void SaveInvitation(StaffInvitation invitation)
    {
        ArgumentNullException.ThrowIfNull(invitation);
        _invitations[invitation.Id] = invitation;
    }
}
