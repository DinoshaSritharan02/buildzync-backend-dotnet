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
public sealed record M2HandlerResult(int StatusCode, object Body, string? ETag)
{
    public const int Created = 201;

    public const int Ok = 200;

    public static M2HandlerResult Success(int statusCode, object body, string? etag) =>
        new(statusCode, body, etag);

    public static M2HandlerResult Problem(string? failure, string traceId, string? detail = null)
    {
        var problem = M2ProblemMapper.FromFailure(failure, traceId, detail);
        return new M2HandlerResult(problem.Status, problem, null);
    }
}

public sealed class M2ApprovedOperations(
    OwnerDraftApplicationService drafts,
    PrivateInvitationApplicationService invitations,
    OwnerQuoteComparisonService comparison)
{
    public async Task<M2HandlerResult> CreateProjectAsync(
        ActorContext? actor,
        OwnerProjectWriteRequest? request,
        string traceId,
        CancellationToken cancellationToken)
    {
        var mapped = M2RequestMaps.CreateDraft(request);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return M2HandlerResult.Problem(mapped.Failure, traceId, mapped.Detail);
        }

        var created = await drafts.CreateAsync(actor, mapped.Value, DateTimeOffset.UtcNow, cancellationToken);
        if (!created.Succeeded || created.Project is null)
        {
            return M2HandlerResult.Problem(created.Failure, traceId);
        }

        var body = M2ResponseMaps.Project(created.Project);
        return M2HandlerResult.Success(M2HandlerResult.Created, body, body.ETag);
    }

    public async Task<M2HandlerResult> ReadProjectAsync(
        ActorContext? actor,
        string projectId,
        string traceId,
        CancellationToken cancellationToken)
    {
        var read = await drafts.ReadAsync(actor, projectId, cancellationToken);
        if (!read.Succeeded || read.Project is null)
        {
            return M2HandlerResult.Problem(read.Failure, traceId);
        }

        var body = M2ResponseMaps.Project(read.Project);
        return M2HandlerResult.Success(M2HandlerResult.Ok, body, body.ETag);
    }

    public async Task<M2HandlerResult> EditProjectAsync(
        ActorContext? actor,
        string projectId,
        OwnerProjectWriteRequest? request,
        string? ifMatch,
        string traceId,
        CancellationToken cancellationToken)
    {
        var precondition = M2Preconditions.ParseIfMatch(ifMatch);
        if (!precondition.Succeeded)
        {
            return M2HandlerResult.Problem(precondition.Failure, traceId);
        }

        var mapped = M2RequestMaps.EditDraft(request);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return M2HandlerResult.Problem(mapped.Failure, traceId, mapped.Detail);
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
            return M2HandlerResult.Problem(edited.Failure, traceId);
        }

        var body = M2ResponseMaps.Project(edited.Project);
        return M2HandlerResult.Success(M2HandlerResult.Ok, body, body.ETag);
    }

    public async Task<M2HandlerResult> SearchDirectoryAsync(
        IReadOnlyDictionary<string, string?>? query,
        string traceId,
        CancellationToken cancellationToken)
    {
        var mapped = M2RequestMaps.DirectoryQuery(query);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return M2HandlerResult.Problem(mapped.Failure, traceId);
        }

        var found = await invitations.SearchDirectoryAsync(mapped.Value, cancellationToken);
        if (!found.Succeeded || found.Directory is null)
        {
            return M2HandlerResult.Problem(found.Failure, traceId);
        }

        return M2HandlerResult.Success(M2HandlerResult.Ok, M2ResponseMaps.Directory(found.Directory), null);
    }

    public async Task<M2HandlerResult> CompareBidsAsync(
        ActorContext? actor,
        string projectId,
        string? tenderRoundId,
        string traceId,
        CancellationToken cancellationToken)
    {
        var compared = await comparison.CompareAsync(actor, projectId, clientOwnerUserId: null, cancellationToken);
        var mapped = M2ResponseMaps.Comparison(compared, tenderRoundId);
        if (!mapped.Accepted || mapped.Value is null)
        {
            return M2HandlerResult.Problem(mapped.Failure ?? compared.Failure, traceId);
        }

        return M2HandlerResult.Success(M2HandlerResult.Ok, mapped.Value, null);
    }

    public Task<M2HandlerResult> DeclineInvitationAsync(
        ActorContext? actor,
        string invitationId,
        TenderDeclineRequest? request,
        string traceId,
        CancellationToken cancellationToken) =>
        RespondAsync(actor, M2RequestMaps.Decline(invitationId, request), traceId, cancellationToken);

    public Task<M2HandlerResult> AcceptInvitationAsync(
        ActorContext? actor,
        string invitationId,
        TenderAcceptRequest? request,
        string traceId,
        CancellationToken cancellationToken) =>
        RespondAsync(actor, M2RequestMaps.Accept(invitationId, request), traceId, cancellationToken);

    private async Task<M2HandlerResult> RespondAsync(
        ActorContext? actor,
        M2Mapped<InvitationResponseInput> mapped,
        string traceId,
        CancellationToken cancellationToken)
    {
        if (!mapped.Accepted || mapped.Value is null)
        {
            return M2HandlerResult.Problem(mapped.Failure, traceId, mapped.Detail);
        }

        var responded = await invitations.RespondAsync(actor, mapped.Value, cancellationToken);
        var invitation = responded.Invitations?.Count == 1 ? responded.Invitations[0] : null;
        if (!responded.Succeeded || invitation is null)
        {
            return M2HandlerResult.Problem(responded.Failure, traceId);
        }

        return M2HandlerResult.Success(M2HandlerResult.Ok, M2ResponseMaps.Invitation(invitation), null);
    }
}
