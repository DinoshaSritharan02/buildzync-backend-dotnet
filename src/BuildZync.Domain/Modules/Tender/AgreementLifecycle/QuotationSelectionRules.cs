using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Modules.Tender.AgreementLifecycle;

public static class QuotationSelectionRules
{
    public static LifecycleOutcome<SelectedQuotation> Select(
        InvitationActor actor,
        Project? project,
        TenderInvitation? invitation,
        Quotation? quotation,
        IReadOnlyList<Quotation> history,
        AgreementSnapshot? existingSelection,
        string? expectedRoundId,
        string? expectedQuotationId,
        int expectedVersion,
        long? expectedProjectRowVersion,
        string? clientOrganisationId,
        DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(clientOrganisationId))
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(
                AgreementLifecycleFailures.ClientOrganisationRejected,
                "The organisation is taken from the invitation, not the client.");
        }

        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.Unauthenticated, "Authentication is required.");
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal))
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.WrongRole, "This action is limited to the project owner.");
        }

        if (project is not null
            && string.Equals(actor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal)
            && !string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal))
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.NotOwner, "The quotation is not available.");
        }

        if (project is null
            || invitation is null
            || quotation is null
            || !string.Equals(invitation.ProjectId, project.Id, StringComparison.Ordinal)
            || !string.Equals(quotation.ProjectId, project.Id, StringComparison.Ordinal)
            || !string.Equals(quotation.TenderInvitationId, invitation.Id, StringComparison.Ordinal)
            || !string.Equals(invitation.TenderRoundId, expectedRoundId, StringComparison.Ordinal)
            || !string.Equals(quotation.OrgId, invitation.OrgId, StringComparison.Ordinal))
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.NotFound, "The quotation is not available.");
        }

        if (expectedProjectRowVersion is not null && project.RowVersion != expectedProjectRowVersion.Value)
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.StaleVersion, "The project changed before selection was stored.");
        }

        if (!string.Equals(quotation.Id, expectedQuotationId, StringComparison.Ordinal)
            || quotation.VersionNo != expectedVersion)
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(
                AgreementLifecycleFailures.StaleVersion,
                "Selection must name the exact submitted quotation version.");
        }

        if (!string.Equals(quotation.Status, QuotationStatuses.Submitted, StringComparison.Ordinal) || quotation.SubmittedAt is null)
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.NotSubmitted, "Only a submitted quotation version can be selected.");
        }

        _ = history;

        if (existingSelection is not null
            && string.Equals(existingSelection.ProjectId, project.Id, StringComparison.Ordinal)
            && !string.Equals(existingSelection.QuotationId, quotation.Id, StringComparison.Ordinal))
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.DuplicateSelection, "This project already has a different selected quotation.");
        }

        if (string.Equals(project.Status, AgreementLifecyclePolicy.ActiveStatusLabel, StringComparison.Ordinal))
        {
            return LifecycleOutcome<SelectedQuotation>.Fail(AgreementLifecycleFailures.AlreadyActive, "An active project cannot receive a new quotation selection.");
        }

        return LifecycleOutcome<SelectedQuotation>.Ready(
            new SelectedQuotation(
                project.Id,
                invitation.TenderRoundId,
                invitation.Id,
                quotation.Id,
                quotation.VersionNo,
                quotation.OrgId,
                actor.UserId,
                now),
            "Quotation version selected. The project was not activated.");
    }
}
