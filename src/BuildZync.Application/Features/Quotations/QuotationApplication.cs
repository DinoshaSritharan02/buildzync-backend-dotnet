using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Features.Quotations;

public interface IQuotationStore
{
    Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Quotation>> ListForInvitationAsync(string invitationId, CancellationToken cancellationToken);

    Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(string quotationId, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the quotation and all of its lines together. NotStored means nothing was committed
    /// and the caller must not read an existing quotation back.
    /// </summary>
    Task<QuotationPersistenceResult> InsertAsync(
        Quotation quotation,
        IReadOnlyList<QuotationLineItem> lines,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replaces lines of a draft while its row version still matches. A false result leaves the stored draft unchanged.
    /// </summary>
    Task<bool> ReplaceDraftAsync(
        Quotation quotation,
        IReadOnlyList<QuotationLineItem> lines,
        long expectedRowVersion,
        CancellationToken cancellationToken);

    /// <summary>
    /// Marks one draft submitted while it is still a draft at the expected row version.
    /// Lines and every other quotation stay unchanged.
    /// </summary>
    Task<bool> SubmitAsync(
        string quotationId,
        long expectedRowVersion,
        DateTimeOffset submittedAt,
        string submittedByUserId,
        CancellationToken cancellationToken);
}

public enum QuotationPersistenceResult
{
    Stored,
    NotStored
}

public sealed class QuotationApplicationService(
    IQuotationStore store,
    IQuotationIdGenerator ids,
    IInvitationClock clock)
{
    public Task<QuotationOutcome> CreateAsync(ActorContext? actor, QuotationDraftInput input, CancellationToken cancellationToken) =>
        ChangeAsync(actor, input.InvitationId, input.ClientOrganisationId, (invitationActor, invitation, memberships, existing) =>
            QuotationRules.Create(invitationActor, invitation, memberships, existing, input, ids, clock.UtcNow),
            persist: true,
            cancellationToken);

    public async Task<QuotationOutcome> ReplaceDraftAsync(
        ActorContext? actor,
        string quotationId,
        QuotationDraftInput input,
        long expectedRowVersion,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = QuotationRules.AuthorizePm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var quotation = await store.FindQuotationAsync(quotationId, cancellationToken);
        var invitation = quotation is null
            ? null
            : await store.FindInvitationAsync(quotation.TenderInvitationId, cancellationToken);
        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var replaced = QuotationRules.ReplaceDraft(
            invitationActor,
            invitation,
            quotation,
            memberships,
            input,
            expectedRowVersion,
            ids,
            clock.UtcNow);
        if (!replaced.Succeeded || replaced.Quotation is null || replaced.Lines is null)
        {
            return replaced;
        }

        var saved = await store.ReplaceDraftAsync(replaced.Quotation, replaced.Lines, expectedRowVersion, cancellationToken);
        return saved
            ? replaced
            : QuotationOutcome.Fail(QuotationFailures.StaleVersion, "The quotation version changed before it was saved.");
    }

    public async Task<QuotationOutcome> SubmitAsync(
        ActorContext? actor,
        string quotationId,
        long expectedRowVersion,
        string? clientOrganisationId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = QuotationRules.AuthorizePm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var quotation = await store.FindQuotationAsync(quotationId, cancellationToken);
        var invitation = quotation is null
            ? null
            : await store.FindInvitationAsync(quotation.TenderInvitationId, cancellationToken);
        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var submitted = QuotationRules.Submit(
            invitationActor,
            invitation,
            quotation,
            memberships,
            clientOrganisationId,
            expectedRowVersion,
            clock.UtcNow);
        if (!submitted.Succeeded || submitted.Quotation is null)
        {
            return submitted;
        }

        var saved = await store.SubmitAsync(
            quotationId,
            expectedRowVersion,
            submitted.Quotation.SubmittedAt!.Value,
            submitted.Quotation.SubmittedByUserId,
            cancellationToken);
        return saved
            ? submitted
            : QuotationOutcome.Fail(QuotationFailures.StaleVersion, "The quotation version changed before it was saved.");
    }

    public async Task<QuotationOutcome> ReviseAsync(
        ActorContext? actor,
        string quotationId,
        string? clientOrganisationId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = QuotationRules.AuthorizePm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var basedOn = await store.FindQuotationAsync(quotationId, cancellationToken);
        var invitation = basedOn is null
            ? null
            : await store.FindInvitationAsync(basedOn.TenderInvitationId, cancellationToken);
        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var existing = invitation is null
            ? []
            : await store.ListForInvitationAsync(invitation.Id, cancellationToken);
        var lines = basedOn is null
            ? []
            : await store.ListLinesAsync(basedOn.Id, cancellationToken);
        var revised = QuotationRules.Revise(
            invitationActor,
            invitation,
            basedOn,
            lines,
            existing,
            memberships,
            clientOrganisationId,
            ids,
            clock.UtcNow);
        if (!revised.Succeeded || revised.Quotation is null || revised.Lines is null)
        {
            return revised;
        }

        var inserted = await store.InsertAsync(revised.Quotation, revised.Lines, cancellationToken);
        return inserted == QuotationPersistenceResult.Stored
            ? revised
            : QuotationOutcome.Fail(QuotationFailures.IdConflict, "The quotation could not be stored.");
    }

    public async Task<QuotationOutcome> ReadAsync(ActorContext? actor, string quotationId, CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = QuotationRules.AuthorizePm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var quotation = await store.FindQuotationAsync(quotationId, cancellationToken);
        var invitation = quotation is null
            ? null
            : await store.FindInvitationAsync(quotation.TenderInvitationId, cancellationToken);
        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var lines = quotation is null ? [] : await store.ListLinesAsync(quotation.Id, cancellationToken);
        return QuotationRules.Read(invitationActor, invitation, quotation, lines, memberships);
    }

    public async Task<QuotationOutcome> ListOwnAsync(ActorContext? actor, string invitationId, CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = QuotationRules.AuthorizePm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var invitation = await store.FindInvitationAsync(invitationId, cancellationToken);
        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var quotations = invitation is null
            ? []
            : await store.ListForInvitationAsync(invitation.Id, cancellationToken);
        return QuotationRules.ListOwn(invitationActor, invitation, quotations, memberships);
    }

    private async Task<QuotationOutcome> ChangeAsync(
        ActorContext? actor,
        string? invitationId,
        string? clientOrganisationId,
        Func<InvitationActor, TenderInvitation?, IReadOnlyList<OrganisationMembership>, IReadOnlyList<Quotation>, QuotationOutcome> build,
        bool persist,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = QuotationRules.AuthorizePm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (!string.IsNullOrWhiteSpace(clientOrganisationId))
        {
            return build(invitationActor, null, [], []);
        }

        var invitation = string.IsNullOrWhiteSpace(invitationId)
            ? null
            : await store.FindInvitationAsync(invitationId, cancellationToken);
        var memberships = actor is null ? [] : await store.ListMembershipsAsync(actor.UserId, cancellationToken);
        var existing = invitation is null ? [] : await store.ListForInvitationAsync(invitation.Id, cancellationToken);
        var built = build(invitationActor, invitation, memberships, existing);
        if (!persist || !built.Succeeded || built.Quotation is null || built.Lines is null)
        {
            return built;
        }

        var inserted = await store.InsertAsync(built.Quotation, built.Lines, cancellationToken);
        return inserted == QuotationPersistenceResult.Stored
            ? built
            : QuotationOutcome.Fail(QuotationFailures.IdConflict, "The quotation could not be stored.");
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
