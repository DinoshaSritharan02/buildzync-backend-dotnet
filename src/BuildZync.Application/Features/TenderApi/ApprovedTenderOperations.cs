using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Identity;
using BuildZync.Contracts;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Contracts.Modules.Tender.Proposed;

namespace BuildZync.Application.Features.TenderApi;

/// <summary>
/// HTTP results for the seven approved M2 operations. Callers supply an actor that
/// was resolved from the M1 session. This type does not publish a route.
/// </summary>
public sealed record TenderHandlerResult(int StatusCode, object Body, string? ETag)
{
    public const int Created = 201;

    public const int Ok = 200;

    public static TenderHandlerResult Success(int statusCode, object body, string? etag) =>
        new(statusCode, body, etag);

    public static TenderHandlerResult Problem(string? failure, string traceId, string? detail = null)
    {
        var problem = TenderProblemMapper.FromFailure(failure, traceId, detail);
        return new TenderHandlerResult(problem.Status, problem, null);
    }
}

public sealed class ApprovedTenderOperations(
    OwnerDraftApplicationService drafts,
    PrivateInvitationApplicationService invitations,
    OwnerQuoteComparisonService comparison)
{
    public async Task<TenderHandlerResult> CreateProjectAsync(
        ActorContext? actor,
        OwnerProjectWriteRequest? request,
        string traceId,
        CancellationToken cancellationToken)
    {
        var mapped = TenderRequestMaps.CreateDraft(request);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return TenderHandlerResult.Problem(mapped.Failure, traceId, mapped.Detail);
        }

        var created = await drafts.CreateAsync(actor, mapped.Value, DateTimeOffset.UtcNow, cancellationToken);
        if (!created.Succeeded || created.Project is null)
        {
            return TenderHandlerResult.Problem(created.Failure, traceId);
        }

        var body = TenderResponseMaps.Project(created.Project);
        return TenderHandlerResult.Success(TenderHandlerResult.Created, body, body.ETag);
    }

    public async Task<TenderHandlerResult> ReadProjectAsync(
        ActorContext? actor,
        string projectId,
        string traceId,
        CancellationToken cancellationToken)
    {
        var read = await drafts.ReadAsync(actor, projectId, cancellationToken);
        if (!read.Succeeded || read.Project is null)
        {
            return TenderHandlerResult.Problem(read.Failure, traceId);
        }

        var body = TenderResponseMaps.Project(read.Project);
        return TenderHandlerResult.Success(TenderHandlerResult.Ok, body, body.ETag);
    }

    public async Task<TenderHandlerResult> EditProjectAsync(
        ActorContext? actor,
        string projectId,
        OwnerProjectWriteRequest? request,
        string? ifMatch,
        string traceId,
        CancellationToken cancellationToken)
    {
        var precondition = TenderPreconditions.ParseIfMatch(ifMatch);
        if (!precondition.Succeeded)
        {
            return TenderHandlerResult.Problem(precondition.Failure, traceId);
        }

        var mapped = TenderRequestMaps.EditDraft(request);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return TenderHandlerResult.Problem(mapped.Failure, traceId, mapped.Detail);
        }

        var edited = await drafts.EditAsync(
            actor,
            projectId,
            mapped.Value,
            precondition.RowVersion,
            DateTimeOffset.UtcNow,
            cancellationToken);
        if (!edited.Succeeded || edited.Project is null)
        {
            return TenderHandlerResult.Problem(edited.Failure, traceId);
        }

        var body = TenderResponseMaps.Project(edited.Project);
        return TenderHandlerResult.Success(TenderHandlerResult.Ok, body, body.ETag);
    }

    public async Task<TenderHandlerResult> SearchDirectoryAsync(
        IReadOnlyDictionary<string, string?>? query,
        string traceId,
        CancellationToken cancellationToken)
    {
        var mapped = TenderRequestMaps.DirectoryQuery(query);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return TenderHandlerResult.Problem(mapped.Failure, traceId);
        }

        var found = await invitations.SearchDirectoryAsync(mapped.Value, cancellationToken);
        if (!found.Succeeded || found.Directory is null)
        {
            return TenderHandlerResult.Problem(found.Failure, traceId);
        }

        return TenderHandlerResult.Success(TenderHandlerResult.Ok, TenderResponseMaps.Directory(found.Directory), null);
    }

    public async Task<TenderHandlerResult> CompareBidsAsync(
        ActorContext? actor,
        string projectId,
        string? tenderRoundId,
        string traceId,
        CancellationToken cancellationToken)
    {
        var compared = await comparison.CompareAsync(actor, projectId, clientOwnerUserId: null, cancellationToken);
        var mapped = TenderResponseMaps.Comparison(compared, tenderRoundId);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return TenderHandlerResult.Problem(mapped.Failure ?? compared.Failure, traceId);
        }

        return TenderHandlerResult.Success(TenderHandlerResult.Ok, mapped.Value, null);
    }

    public Task<TenderHandlerResult> DeclineInvitationAsync(
        ActorContext? actor,
        string invitationId,
        TenderDeclineRequest? request,
        string traceId,
        CancellationToken cancellationToken) =>
        RespondAsync(actor, TenderRequestMaps.Decline(invitationId, request), traceId, cancellationToken);

    public Task<TenderHandlerResult> AcceptInvitationAsync(
        ActorContext? actor,
        string invitationId,
        TenderAcceptRequest? request,
        string traceId,
        CancellationToken cancellationToken) =>
        RespondAsync(actor, TenderRequestMaps.Accept(invitationId, request), traceId, cancellationToken);

    private async Task<TenderHandlerResult> RespondAsync(
        ActorContext? actor,
        TenderMapped<InvitationResponseInput> mapped,
        string traceId,
        CancellationToken cancellationToken)
    {
        if (!mapped.Accepted || mapped.Value is null)
        {
            return TenderHandlerResult.Problem(mapped.Failure, traceId, mapped.Detail);
        }

        var responded = await invitations.RespondAsync(actor, mapped.Value, cancellationToken);
        var invitation = responded.Invitations?.Count == 1 ? responded.Invitations[0] : null;
        if (!responded.Succeeded || invitation is null)
        {
            return TenderHandlerResult.Problem(responded.Failure, traceId);
        }

        return TenderHandlerResult.Success(TenderHandlerResult.Ok, TenderResponseMaps.Invitation(invitation), null);
    }
}
