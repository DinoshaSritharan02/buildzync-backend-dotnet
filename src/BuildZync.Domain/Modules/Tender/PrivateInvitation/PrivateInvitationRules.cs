using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;

namespace BuildZync.Domain.Modules.Tender.PrivateInvitation;

public static class PrivateInvitationRules
{
    public static bool IsEligible(Organisation organisation, DateOnly asOf)
    {
        if (!string.Equals(organisation.VerificationState, ContractorVerificationStates.Verified, StringComparison.Ordinal))
        {
            return false;
        }

        // 3-Tier Trust Badge model: IdentityVerified, BusinessVerified, and CidaVerified remain eligible
        // (an expired CIDA certificate auto-downgrades to BusinessVerified rather than hiding the contractor).
        var storedTier = ContractorVerificationTiers.Normalize(organisation.VerificationTier);
        if (storedTier != ContractorVerificationTiers.None)
        {
            return true;
        }

        // Legacy fallback for organisations without an explicit VerificationTier
        return organisation.VerificationExpiresAt is not DateOnly expiry || expiry >= asOf;
    }

    public static PrivateInvitationOutcome Search(
        IReadOnlyList<Organisation> organisations,
        ContractorDirectoryFilter filter,
        DateOnly asOf)
    {
        var district = Normalize(filter.District);
        var grade = Normalize(filter.CidaGrade);
        var category = Normalize(filter.Category);
        var cards = organisations
            .Where(organisation => IsEligible(organisation, asOf))
            .Where(organisation => !filter.FeaturedOnly || organisation.FeaturedOnLanding)
            .Where(organisation => district is null
                || organisation.ServiceDistricts.Contains("All Island", StringComparer.OrdinalIgnoreCase)
                || organisation.ServiceDistricts.Contains(district, StringComparer.OrdinalIgnoreCase))
            .Where(organisation => grade is null || (organisation.GetEffectiveVerificationTier(asOf) == ContractorVerificationTiers.CidaVerified && string.Equals(organisation.CidaGrade, grade, StringComparison.Ordinal)))
            .Where(organisation => category is null || organisation.ServiceCategories.Contains(category, StringComparer.Ordinal))
            .OrderBy(organisation => organisation.Id, StringComparer.Ordinal)
            .Select(organisation => ToPublicCard(organisation, asOf))
            .ToArray();
        return PrivateInvitationOutcome.Found(cards);
    }

    public static PrivateInvitationOutcome Issue(
        InvitationActor actor,
        Project? project,
        IReadOnlyList<Organisation> organisations,
        IReadOnlyList<TenderInvitation> existingInvitations,
        InvitationIssueInput input,
        IPrivateInvitationIdGenerator ids,
        DateTimeOffset now)
    {
        var gate = RequireOwner(actor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedOwnerUserId))
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.ClientOwnerRejected,
                "The owner is taken from the authenticated session.");
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedProjectId))
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.ClientProjectIdRejected,
                "The project id is taken from the stored project.");
        }

        if (project is null || string.IsNullOrWhiteSpace(input.ProjectId)
            || !string.Equals(project.Id, input.ProjectId, StringComparison.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.NotFound, "The project is not available.");
        }

        if (!string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.NotOwner, "The project is not available.");
        }

        if (!string.Equals(project.Status, OwnerDraftRules.StoredDraftStatus, StringComparison.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.NotDraft,
                "Invitations can be recorded only for a draft project.");
        }

        if (input.Kind is not (InvitationKinds.DirectQuotation or InvitationKinds.Competitive))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.InvalidMetadata, "The invitation kind is not available.");
        }

        if (input.SubmissionDeadline is not DateOnly deadline)
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.InvalidMetadata,
                "A submission deadline is required.");
        }

        var orgIds = (input.ContractorOrgIds ?? [])
            .Select(id => id?.Trim())
            .ToArray();
        if (orgIds.Any(string.IsNullOrWhiteSpace))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.FirmNotFound, "The contractor is not available.");
        }

        if (orgIds.Distinct(StringComparer.Ordinal).Count() != orgIds.Length)
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.DuplicateFirm, "That contractor is already selected.");
        }

        var countAccepted = input.Kind == InvitationKinds.DirectQuotation
            ? orgIds.Length == 1
            : orgIds.Length is >= 2 and <= 3;
        if (!countAccepted)
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.FirmCountRejected,
                "A direct request uses one firm and a competitive tender uses two or three.");
        }

        var byId = organisations.ToDictionary(organisation => organisation.Id, StringComparer.Ordinal);
        foreach (var orgId in orgIds)
        {
            if (!byId.TryGetValue(orgId!, out var organisation))
            {
                return PrivateInvitationOutcome.Fail(InvitationFailures.FirmNotFound, "The contractor is not available.");
            }

            if (!IsEligible(organisation, DateOnly.FromDateTime(now.UtcDateTime)))
            {
                return PrivateInvitationOutcome.Fail(InvitationFailures.FirmIneligible, "The contractor is not eligible.");
            }

            if (existingInvitations.Any(invitation =>
                    string.Equals(invitation.ProjectId, project.Id, StringComparison.Ordinal)
                    && string.Equals(invitation.OrgId, orgId, StringComparison.Ordinal)
                    && invitation.Status is not ("Cancelled" or "Declined" or "Expired")))
            {
                return PrivateInvitationOutcome.Fail(
                    InvitationFailures.DuplicateFirm,
                    "That contractor already has an invitation for this project.");
            }
        }

        var title = project.Title.Trim();
        if (title.Length is 0 or > 200)
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.InvalidMetadata, "The project title cannot be used as a tender title.");
        }

        var submissionDeadlineAt = input.SubmissionWindowDays is int swDays
            ? now.AddDays(swDays)
            : new DateTimeOffset(deadline.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var storedDeadline = input.SubmissionWindowDays.HasValue
            ? DateOnly.FromDateTime(submissionDeadlineAt.UtcDateTime)
            : deadline;
        DateTimeOffset? responseDueAt = input.AwardWindowDays is int awDays
            ? now.AddDays(awDays)
            : null;

        var round = new TenderRound
        {
            Id = ids.NewRoundId(),
            ProjectId = project.Id,
            OwnerUserId = actor.UserId!,
            Kind = input.Kind,
            Status = RoundStatuses.Open,
            SubmissionDeadlineAt = submissionDeadlineAt,
            TargetBudgetDisclosed = input.DiscloseBudget,
            ScopeVersion = 1,
            CreatedAt = now
        };
        var invitations = orgIds.Select(orgId => new TenderInvitation
        {
            Id = ids.NewInvitationId(),
            ProjectId = project.Id,
            OrgId = orgId!,
            InvitedByUserId = actor.UserId!,
            TenderTitle = title,
            TenderRefNo = ids.NewTenderRef(),
            Status = InvitationStatuses.Invited,
            SubmissionDeadline = storedDeadline,
            SubmittedQuotationId = null,
            DeclinedReason = null,
            CreatedAt = now,
            UpdatedAt = now,
            TenderRoundId = round.Id,
            AcceptedAt = null,
            ResponseDueAt = responseDueAt
        }).ToArray();
        return PrivateInvitationOutcome.Issued(round, invitations);
    }

    public static PrivateInvitationOutcome AuthorizeOwner(InvitationActor actor) => RequireOwner(actor);

    public static PrivateInvitationOutcome AuthorizeContractorPm(InvitationActor actor) => RequireContractorPm(actor);

    public static PrivateInvitationOutcome ReadForOwner(InvitationActor actor, Project? project, IReadOnlyList<TenderInvitation> invitations)
    {
        var gate = RequireOwner(actor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (project is null || !string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.NotOwner, "The project is not available.");
        }

        var visible = invitations
            .Where(invitation => string.Equals(invitation.ProjectId, project.Id, StringComparison.Ordinal))
            .ToArray();
        return PrivateInvitationOutcome.Visible(visible);
    }

    public static PrivateInvitationOutcome ReadOwn(
        InvitationActor actor,
        string userId,
        IReadOnlyList<OrganisationMembership> memberships,
        TenderInvitation? invitation)
    {
        var gate = RequireContractorPm(actor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (invitation is null || !ActivePmOrgIds(userId, memberships).Contains(invitation.OrgId, StringComparer.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.NotFound, "The invitation is not available.");
        }

        return PrivateInvitationOutcome.Visible([invitation]);
    }

    public static PrivateInvitationOutcome ListOwn(
        InvitationActor actor,
        string userId,
        IReadOnlyList<OrganisationMembership> memberships,
        IReadOnlyList<TenderInvitation> invitations)
    {
        var gate = RequireContractorPm(actor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var orgIds = ActivePmOrgIds(userId, memberships);
        var visible = invitations
            .Where(invitation => orgIds.Contains(invitation.OrgId, StringComparer.Ordinal))
            .ToArray();
        return PrivateInvitationOutcome.Visible(visible);
    }

    public static PrivateInvitationOutcome Respond(
        InvitationActor actor,
        string userId,
        IReadOnlyList<OrganisationMembership> memberships,
        TenderInvitation? invitation,
        InvitationResponseInput input,
        DateTimeOffset now)
    {
        var gate = RequireContractorPm(actor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedOrganisationId))
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.ClientOrganisationRejected,
                "The organisation is taken from the stored invitation.");
        }

        if (invitation is null
            || !string.Equals(invitation.Id, input.InvitationId, StringComparison.Ordinal)
            || !ActivePmOrgIds(userId, memberships).Contains(invitation.OrgId, StringComparer.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.NotFound, "The invitation is not available.");
        }

        if (!string.Equals(invitation.Status, InvitationStatuses.Invited, StringComparison.Ordinal)
            || invitation.SubmittedQuotationId is not null
            || invitation.AcceptedAt is not null)
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.InvalidTransition,
                "The invitation has already been answered.");
        }

        if (invitation.SubmissionDeadline != default
            && DateOnly.FromDateTime(now.UtcDateTime) > invitation.SubmissionDeadline)
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.InvalidTransition,
                "The tender response deadline has expired.");
        }

        var next = Copy(invitation);
        if (string.Equals(input.Decision, InvitationDecisions.Accept, StringComparison.Ordinal))
        {
            next.Status = "Accepted";
            next.AcceptedAt = now;
            next.DeclinedReason = null;
        }
        else if (string.Equals(input.Decision, InvitationDecisions.Decline, StringComparison.Ordinal))
        {
            var reasonCode = input.ReasonCode?.Trim();
            var explanation = input.Explanation?.Trim();
            if (string.IsNullOrEmpty(explanation) && string.IsNullOrEmpty(reasonCode))
            {
                return PrivateInvitationOutcome.Fail(
                    InvitationFailures.InvalidMetadata,
                    "A decline explanation is required.");
            }

            next.Status = "Declined";
            next.AcceptedAt = null;
            next.DeclinedReason = !string.IsNullOrEmpty(reasonCode) && !string.IsNullOrEmpty(explanation)
                ? $"[{reasonCode}] {explanation}"
                : !string.IsNullOrEmpty(explanation)
                    ? explanation
                    : reasonCode;
        }
        else
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.InvalidMetadata, "The response is not available.");
        }

        next.UpdatedAt = now;
        next.SubmittedQuotationId = null;
        return PrivateInvitationOutcome.Visible([next]);
    }

    public static PrivateInvitationOutcome ReadSharedDocument(
        InvitationActor actor,
        string userId,
        IReadOnlyList<OrganisationMembership> memberships,
        TenderInvitation? invitation,
        TenderInvitationDocument? document)
    {
        var gate = RequireContractorPm(actor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (invitation is null
            || document is null
            || document.RevokedAt is not null
            || !string.Equals(document.TenderInvitationId, invitation.Id, StringComparison.Ordinal)
            || !ActivePmOrgIds(userId, memberships).Contains(invitation.OrgId, StringComparer.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.NotFound, "The tender file is not available.");
        }

        return PrivateInvitationOutcome.Shared(
            new InvitationDocumentView(document.Id, invitation.Id, document.ProjectAttachmentId));
    }

    public static IReadOnlyList<string> ActivePmOrgIds(string userId, IReadOnlyList<OrganisationMembership> memberships) =>
        memberships
            .Where(membership =>
                string.Equals(membership.UserId, userId, StringComparison.Ordinal)
                && string.Equals(membership.MembershipRole, AccountCategories.ContractorPm, StringComparison.Ordinal)
                && string.Equals(membership.Status, "Active", StringComparison.Ordinal)
                && membership.RevokedAt is null)
            .Select(membership => membership.OrgId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static PrivateInvitationOutcome RequireOwner(InvitationActor actor)
    {
        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.Unauthenticated, "Authentication is required.");
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.WrongRole, "This action is limited to the project owner.");
        }

        return PrivateInvitationOutcome.Visible([]);
    }

    private static PrivateInvitationOutcome RequireContractorPm(InvitationActor actor)
    {
        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.Unauthenticated, "Authentication is required.");
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            return PrivateInvitationOutcome.Fail(InvitationFailures.WrongRole, "This action is limited to the contractor PM.");
        }

        return PrivateInvitationOutcome.Visible([]);
    }

    private static ContractorPublicCard ToPublicCard(Organisation organisation, DateOnly asOf)
    {
        var effectiveTier = organisation.GetEffectiveVerificationTier(asOf);
        var isCidaActive = effectiveTier == ContractorVerificationTiers.CidaVerified;
        var effectiveGrade = isCidaActive ? organisation.CidaGrade : string.Empty;
        var effectiveScope = organisation.IsCidaExpired(asOf)
            ? ContractorVerificationTiers.DefaultScopeLabel(ContractorVerificationTiers.BusinessVerified)
            : (!string.IsNullOrWhiteSpace(organisation.VerifiedScopeLabel)
                ? organisation.VerifiedScopeLabel
                : ContractorVerificationTiers.DefaultScopeLabel(effectiveTier, effectiveGrade));

        return new ContractorPublicCard(
            organisation.Id,
            organisation.TradingName,
            effectiveGrade,
            organisation.LocationSummary,
            organisation.ServiceCategories.ToArray(),
            organisation.ServiceDistricts.ToArray(),
            organisation.ExperienceYears,
            organisation.OnTimeRatePct,
            organisation.RatingAvg,
            organisation.ReviewCount,
            organisation.CompletedBuildsCount,
            organisation.Bio,
            organisation.ThumbnailUrl,
            organisation.CoverImageUrl,
            effectiveScope,
            organisation.VerificationState,
            organisation.FeaturedOnLanding,
            effectiveTier,
            isCidaActive ? organisation.CidaRegNo : null,
            isCidaActive ? organisation.CidaSpecialty : null,
            (organisation.CidaExpiresAt ?? organisation.VerificationExpiresAt)?.ToString("yyyy-MM-dd"),
            isCidaActive);
    }

    private static TenderInvitation Copy(TenderInvitation source) => new()
    {
        Id = source.Id,
        ProjectId = source.ProjectId,
        OrgId = source.OrgId,
        InvitedByUserId = source.InvitedByUserId,
        TenderTitle = source.TenderTitle,
        TenderRefNo = source.TenderRefNo,
        Status = source.Status,
        SubmissionDeadline = source.SubmissionDeadline,
        SubmittedQuotationId = source.SubmittedQuotationId,
        DeclinedReason = source.DeclinedReason,
        CreatedAt = source.CreatedAt,
        UpdatedAt = source.UpdatedAt,
        TenderRoundId = source.TenderRoundId,
        AcceptedAt = source.AcceptedAt,
        ResponseDueAt = source.ResponseDueAt
    };

    private static string? Normalize(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
