using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Communications;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-8/14 project chat HTTP: open/join, role-filtered threads, append-only posts/revisions.
/// </summary>
public static class ActiveProjectChatEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectChatEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/chat/threads", ListThreads)
            .WithName("ListChatThreads")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List chat threads visible to the calling role (membership required).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/chat/threads/{threadId:guid}",
                GetThread)
            .WithName("GetChatThread")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one chat thread when the actor is a member.");

        app.MapPost("/v1/projects/{projectId:guid}/chat/threads", OpenThread)
            .WithName("OpenChatThread")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Open a project chat thread and join as the creating member.");

        app.MapPost(
                "/v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/join",
                JoinThread)
            .WithName("JoinChatThread")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Join an existing thread when role visibility allows.");

        app.MapGet(
                "/v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/messages",
                ListMessages)
            .WithName("ListChatMessages")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List ordered append-only messages for a thread the actor can access.");

        app.MapPost(
                "/v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/messages",
                PostMessage)
            .WithName("PostChatMessage")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Post an append-only message (prior rows are never mutated).");

        app.MapPost(
                "/v1/projects/{projectId:guid}/chat/threads/{threadId:guid}/messages/{messageId:guid}/revisions",
                ReviseMessage)
            .WithName("ReviseChatMessage")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Append a revision row; original message body stays immutable.");

        // Register v2.3 synonym paths (same handlers as chat/threads*).
        app.MapGet("/v1/projects/{projectId:guid}/conversations", ListThreads)
            .WithName("ListProjectConversations")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List project channel threads (register synonym of chat/threads).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/conversations/{threadId:guid}",
                GetThread)
            .WithName("GetProjectConversation")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Get one conversation thread (register synonym of chat/threads/{id}).");

        app.MapPost("/v1/projects/{projectId:guid}/conversations", OpenThread)
            .WithName("OpenProjectConversation")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Open a project conversation (register synonym of chat/threads).");

        app.MapPost(
                "/v1/projects/{projectId:guid}/conversations/{threadId:guid}/join",
                JoinThread)
            .WithName("JoinProjectConversation")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Join a conversation thread (register synonym of chat/threads/{id}/join).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/conversations/{threadId:guid}/messages",
                ListMessages)
            .WithName("ListConversationMessages")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Fetch conversation messages (register synonym of chat messages).");

        app.MapPost(
                "/v1/projects/{projectId:guid}/conversations/{threadId:guid}/messages",
                PostMessage)
            .WithName("PostConversationMessage")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Post conversation message (register synonym of chat messages).");

        return app;
    }

    private static async Task<IResult> ListThreads(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return Unavailable();

        var threads = await workspace.ListThreadsAsync(projectId, gate.Actor!, cancellationToken);
        var payload = threads.Select(ToThreadDto).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> GetThread(
        Guid projectId,
        Guid threadId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveThreadMember(
            httpContext, actorFactory, services, projectId, threadId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        return Results.Ok(ToThreadDto(ctx.Thread!));
    }

    private static async Task<IResult> OpenThread(
        Guid projectId,
        ChatOpenThreadRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.ThreadKind))
            return BadRequest("threadKind is required.");

        if (!Enum.TryParse<ChatThreadKind>(request.ThreadKind, ignoreCase: true, out var kind))
            return BadRequest($"Unknown threadKind '{request.ThreadKind}'.");

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return Unavailable();

        var opened = ProjectChatService.OpenThread(
            gate.Actor!, projectId, kind, DateTimeOffset.UtcNow);
        if (!opened.IsSuccess)
            return ChatFailure(opened.Error!);

        var joined = ProjectChatService.JoinThread(
            gate.Actor!, opened.Value!, DateTimeOffset.UtcNow);
        if (!joined.IsSuccess)
            return ChatFailure(joined.Error!);

        workspace.SaveThread(opened.Value!, joined.Value!);
        await Task.CompletedTask;
        return Results.Ok(ToThreadDto(opened.Value!));
    }

    private static async Task<IResult> JoinThread(
        Guid projectId,
        Guid threadId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return Unavailable();

        var thread = await workspace.GetThreadAsync(projectId, threadId, gate.Actor!, cancellationToken);
        if (thread is null)
            return Results.NotFound();

        var memberships = await workspace.ListMembershipsAsync(threadId, cancellationToken);
        if (memberships.Any(m => m.UserId == gate.Actor!.UserId && m.ThreadId == threadId))
            return Results.Ok(ToThreadDto(thread));

        var joined = ProjectChatService.JoinThread(gate.Actor!, thread, DateTimeOffset.UtcNow);
        if (!joined.IsSuccess)
            return ChatFailure(joined.Error!);

        workspace.SaveMembership(joined.Value!);
        return Results.Ok(ToThreadDto(thread));
    }

    private static async Task<IResult> ListMessages(
        Guid projectId,
        Guid threadId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        ChatProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveThreadMember(
            httpContext, actorFactory, services, projectId, threadId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var messages = await ctx.Workspace!.ListMessagesAsync(threadId, cancellationToken);
        return Results.Ok(projection.ProjectOrdered(messages));
    }

    private static async Task<IResult> PostMessage(
        Guid projectId,
        Guid threadId,
        ChatPostMessageRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        ChatProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveThreadMember(
            httpContext, actorFactory, services, projectId, threadId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return BadRequest("Request body is required.");

        var memberships = await ctx.Workspace!.ListMembershipsAsync(threadId, cancellationToken);
        var existing = await ctx.Workspace.ListMessagesAsync(threadId, cancellationToken);

        var posted = ProjectChatService.PostMessage(
            ctx.Actor!,
            ctx.Thread!,
            memberships,
            request.BodyText,
            DateTimeOffset.UtcNow,
            existing,
            request.SourceLocale);

        if (!posted.IsSuccess)
            return ChatFailure(posted.Error!);

        ctx.Workspace.SaveMessage(posted.Value!.Message, posted.Value.OutboxEntries);
        return Results.Ok(projection.Project(posted.Value.Message));
    }

    private static async Task<IResult> ReviseMessage(
        Guid projectId,
        Guid threadId,
        Guid messageId,
        ChatReviseMessageRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        ChatProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveThreadMember(
            httpContext, actorFactory, services, projectId, threadId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return BadRequest("Request body is required.");

        var memberships = await ctx.Workspace!.ListMembershipsAsync(threadId, cancellationToken);
        var existing = await ctx.Workspace.ListMessagesAsync(threadId, cancellationToken);
        var original = existing.FirstOrDefault(m => m.Id == messageId);
        if (original is null)
            return Results.NotFound();

        var revised = ProjectChatService.AppendRevision(
            ctx.Actor!,
            ctx.Thread!,
            memberships,
            original,
            request.BodyText,
            DateTimeOffset.UtcNow,
            existing,
            request.SourceLocale);

        if (!revised.IsSuccess)
            return ChatFailure(revised.Error!);

        ctx.Workspace.SaveMessage(revised.Value!.Message, revised.Value.OutboxEntries);
        return Results.Ok(projection.Project(revised.Value.Message));
    }

    private static ChatThreadSummaryDto ToThreadDto(ProjectChatThread t) =>
        new(
            t.Id,
            t.ProjectId,
            t.ThreadKind.ToString(),
            t.Visibility.ToString(),
            t.CreatedByUserId,
            t.CreatedAt);

    private static async Task<(
        ActorContext? Actor,
        ProjectChatThread? Thread,
        IChatWorkspace? Workspace,
        IResult? Error)> ResolveThreadMember(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid threadId,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        var thread = await workspace.GetThreadAsync(projectId, threadId, gate.Actor!, cancellationToken);
        if (thread is null)
            return (null, null, null, Results.NotFound());

        var memberships = await workspace.ListMembershipsAsync(threadId, cancellationToken);
        if (!memberships.Any(m => m.UserId == gate.Actor!.UserId && m.ThreadId == threadId))
        {
            return (null, null, null, Results.Json(
                new
                {
                    title = "Forbidden",
                    status = StatusCodes.Status403Forbidden,
                    code = CommunicationsErrorCode.MembershipDenied,
                    detail = "Actor is not a member of this chat thread."
                },
                statusCode: StatusCodes.Status403Forbidden));
        }

        return (gate.Actor, thread, workspace, null);
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveAssigned(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, gate.Error);

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return (null, Results.NotFound());

        return (gate.Actor, null);
    }

    private static IResult ChatFailure(CommunicationsError error)
    {
        var status = error.Code switch
        {
            CommunicationsErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            CommunicationsErrorCode.MembershipDenied => StatusCodes.Status403Forbidden,
            CommunicationsErrorCode.CrossProjectDenied => StatusCodes.Status403Forbidden,
            CommunicationsErrorCode.MessageImmutable => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Chat mutation rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
            statusCode: StatusCodes.Status400BadRequest);

    private static IResult Unavailable() =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
