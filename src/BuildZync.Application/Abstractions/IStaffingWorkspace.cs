using BuildZync.Domain.Modules.Staffing;

namespace BuildZync.Application.Abstractions;

/// <summary>Staff assignment / invite port for Active Project HTTP (M4-03).</summary>
public interface IStaffingWorkspace
{
    Task<IReadOnlyList<StaffAssignment>> ListAssignmentsAsync(
        Guid organisationId,
        Guid? projectId = null,
        CancellationToken cancellationToken = default);

    Task<StaffAssignment?> GetAssignmentAsync(
        Guid assignmentId,
        CancellationToken cancellationToken = default);

    void SaveAssignment(StaffAssignment assignment);

    Task<IReadOnlyList<StaffInvitation>> ListInvitationsAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default);

    Task<StaffInvitation?> GetInvitationAsync(
        Guid invitationId,
        CancellationToken cancellationToken = default);

    void SaveInvitation(StaffInvitation invitation);
}
