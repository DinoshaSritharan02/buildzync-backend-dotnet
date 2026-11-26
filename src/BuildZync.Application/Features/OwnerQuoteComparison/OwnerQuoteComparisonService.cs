using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Comparison;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Features.OwnerQuoteComparison;

public interface IOwnerQuoteComparisonStore
{
    Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken);

    Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken);

    Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken);

    Task<TenderRound?> FindRoundAsync(string roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(string projectId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Quotation>> ListQuotationsAsync(
        IReadOnlyCollection<string> invitationIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(
        IReadOnlyCollection<string> quotationIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Organisation>> ListOrganisationsAsync(
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken);
}

public sealed class OwnerQuoteComparisonService(IOwnerQuoteComparisonStore store)
{
    public async Task<OwnerComparisonOutcome> CompareAsync(
        ActorContext? actor,
        string projectId,
        string? clientOwnerUserId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = OwnerComparisonRules.Authorize(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (!string.IsNullOrWhiteSpace(clientOwnerUserId))
        {
            return OwnerComparisonRules.Compare(invitationActor, null, [], [], [], [], clientOwnerUserId);
        }

        var project = await store.FindProjectAsync(projectId, cancellationToken);
        if (project is null || !string.Equals(project.OwnerUserId, invitationActor.UserId, StringComparison.Ordinal))
        {
            return OwnerComparisonOutcome.Fail(ComparisonFailures.NotOwner, "The project is not available.");
        }

        var invitations = await store.ListInvitationsAsync(project.Id, cancellationToken);
        var invitationIds = invitations.Select(invitation => invitation.Id).ToArray();
        var quotations = invitationIds.Length == 0
            ? []
            : await store.ListQuotationsAsync(invitationIds, cancellationToken);
        var quotationIds = quotations.Select(quotation => quotation.Id).ToArray();
        var lines = quotationIds.Length == 0
            ? []
            : await store.ListLinesAsync(quotationIds, cancellationToken);
        var organisationIds = invitations.Select(invitation => invitation.OrgId).Distinct(StringComparer.Ordinal).ToArray();
        var organisations = organisationIds.Length == 0
            ? []
            : await store.ListOrganisationsAsync(organisationIds, cancellationToken);
        return OwnerComparisonRules.Compare(
            invitationActor,
            project,
            invitations,
            quotations,
            lines,
            organisations,
            null);
    }

    public async Task<OwnerQuotationDetailOutcome> ReadSubmittedAsync(
        ActorContext? actor,
        string? quotationId,
        string? clientOwnerUserId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = OwnerComparisonRules.Authorize(invitationActor);
        if (!gate.Succeeded)
        {
            return OwnerQuotationDetailOutcome.Fail(gate.Failure!, gate.Message);
        }

        if (!string.IsNullOrWhiteSpace(clientOwnerUserId))
        {
            return OwnerQuotationDetailOutcome.Fail(
                ComparisonFailures.ClientOwnerRejected,
                "The owner is taken from the authenticated session.");
        }

        if (string.IsNullOrWhiteSpace(quotationId))
        {
            return OwnerQuotationDetailOutcome.Fail(ComparisonFailures.NotFound, "The quotation is not available.");
        }

        var quotation = await store.FindQuotationAsync(quotationId, cancellationToken);
        var invitation = quotation is null
            ? null
            : await store.FindInvitationAsync(quotation.TenderInvitationId, cancellationToken);
        var round = invitation is null
            ? null
            : await store.FindRoundAsync(invitation.TenderRoundId, cancellationToken);
        var project = quotation is null
            ? null
            : await store.FindProjectAsync(quotation.ProjectId, cancellationToken);
        var organisation = invitation is null
            ? null
            : (await store.ListOrganisationsAsync([invitation.OrgId], cancellationToken))
                .FirstOrDefault(candidate => string.Equals(candidate.Id, invitation.OrgId, StringComparison.Ordinal));
        var preview = OwnerComparisonRules.ReadSubmitted(
            invitationActor,
            quotationId,
            quotation,
            invitation,
            round,
            project,
            [],
            organisation,
            null);
        if (!preview.Succeeded || quotation is null)
        {
            return preview;
        }

        var lines = await store.ListLinesAsync([quotation.Id], cancellationToken);
        return OwnerComparisonRules.ReadSubmitted(
            invitationActor,
            quotationId,
            quotation,
            invitation,
            round,
            project,
            lines,
            organisation,
            null);
    }

    private static InvitationActor ToActor(ActorContext? actor) =>
        actor is null
            ? new InvitationActor(null, null, false)
            : new InvitationActor(actor.UserId, MapCategory(actor.Role), true);

    private static string MapCategory(ActorRole role) => role switch
    {
        ActorRole.Owner => AccountCategories.ProjectOwner,
        ActorRole.ContractorPm => AccountCategories.ContractorPm,
        ActorRole.SiteSupervisor => AccountCategories.SiteSupervisor,
        ActorRole.PlatformAdmin => AccountCategories.PlatformAdmin,
        _ => "Unknown"
    };
}
