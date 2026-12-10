namespace BuildZync.Domain.Modules.Staffing;

/// <summary>Auth-independent staff invitation lifecycle (M4-03).</summary>
public static class StaffInviteService
{
    public static StaffingResult<StaffInvitation> Create(
        Guid organisationId,
        Guid invitedByUserId,
        string email,
        string phone,
        string fullName,
        StaffAssignedRole role,
        string inviteTokenHash,
        DateTimeOffset createdAt,
        TimeSpan? ttl = null,
        Guid? invitationId = null)
    {
        if (role != StaffAssignedRole.SiteSupervisor)
        {
            return StaffingResult<StaffInvitation>.Fail(
                StaffingErrorCode.RoleNotAllowed,
                "Only SiteSupervisor invitations are enabled in M4-03; SiteEngineer remains feature-gated.");
        }

        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(phone) ||
            string.IsNullOrWhiteSpace(fullName) ||
            string.IsNullOrWhiteSpace(inviteTokenHash))
        {
            return StaffingResult<StaffInvitation>.Fail(
                StaffingErrorCode.InvalidInviteState,
                "Invitation email, phone, full name and token hash are required.");
        }

        var invite = new StaffInvitation(
            invitationId ?? Guid.NewGuid(),
            organisationId,
            invitedByUserId,
            email.Trim(),
            phone.Trim(),
            fullName.Trim(),
            role,
            StaffInviteStatus.Pending,
            createdAt.Add(ttl ?? TimeSpan.FromDays(7)),
            createdAt,
            inviteTokenHash);

        return StaffingResult<StaffInvitation>.Ok(invite);
    }

    public static StaffingResult<StaffInvitation> Accept(
        StaffInvitation invitation,
        Guid acceptedUserId,
        DateTimeOffset acceptedAt)
    {
        if (invitation.Status == StaffInviteStatus.Revoked || invitation.RevokedAt is not null)
        {
            return StaffingResult<StaffInvitation>.Fail(
                StaffingErrorCode.InviteRevoked,
                $"Invitation '{invitation.Id}' was revoked and cannot be accepted.");
        }

        if (invitation.Status == StaffInviteStatus.Expired || acceptedAt >= invitation.ExpiresAt)
        {
            return StaffingResult<StaffInvitation>.Fail(
                StaffingErrorCode.InviteExpired,
                $"Invitation '{invitation.Id}' has expired.");
        }

        if (invitation.Status != StaffInviteStatus.Pending)
        {
            return StaffingResult<StaffInvitation>.Fail(
                StaffingErrorCode.InvalidInviteState,
                $"Invitation '{invitation.Id}' is {invitation.Status}, expected Pending.");
        }

        var accepted = invitation with
        {
            Status = StaffInviteStatus.Accepted,
            AcceptedAt = acceptedAt,
            AcceptedUserId = acceptedUserId
        };

        return StaffingResult<StaffInvitation>.Ok(accepted);
    }

    public static StaffingResult<StaffInvitation> Revoke(
        StaffInvitation invitation,
        DateTimeOffset revokedAt)
    {
        if (invitation.Status == StaffInviteStatus.Accepted)
        {
            return StaffingResult<StaffInvitation>.Fail(
                StaffingErrorCode.InvalidInviteState,
                "Accepted invitations cannot be revoked; revoke the project assignment instead.");
        }

        if (invitation.Status == StaffInviteStatus.Revoked)
        {
            return StaffingResult<StaffInvitation>.Fail(
                StaffingErrorCode.InviteRevoked,
                $"Invitation '{invitation.Id}' is already revoked.");
        }

        var revoked = invitation with
        {
            Status = StaffInviteStatus.Revoked,
            RevokedAt = revokedAt
        };

        return StaffingResult<StaffInvitation>.Ok(revoked);
    }

    public static StaffingResult<StaffInvitation> MarkExpiredIfNeeded(
        StaffInvitation invitation,
        DateTimeOffset now)
    {
        if (invitation.Status != StaffInviteStatus.Pending)
            return StaffingResult<StaffInvitation>.Ok(invitation);

        if (now < invitation.ExpiresAt)
            return StaffingResult<StaffInvitation>.Ok(invitation);

        return StaffingResult<StaffInvitation>.Ok(
            invitation with { Status = StaffInviteStatus.Expired });
    }
}
