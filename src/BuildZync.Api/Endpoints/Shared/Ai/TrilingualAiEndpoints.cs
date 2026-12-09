using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.AiServices;
using BuildZync.Contracts.Modules.AiServices;
using BuildZync.Domain.Common;

namespace BuildZync.Api.Endpoints.Shared.Ai;

public static class TrilingualAiEndpoints
{
    public static IEndpointRouteBuilder MapTrilingualAiEndpoints(this IEndpointRouteBuilder app)
    {
        // AI 09: Trilingual Voice Daily Log Draft
        app.MapPost("/v1/supervisor/projects/{projectId}/ai/daily-log-transcribe", DraftVoiceDailyLog)
            .WithName("TranscribeVoiceDailyLog")
            .WithTags("Site Supervisor - AI 09 Trilingual Voice Log")
            .WithSummary("AI 09: Transcribes trilingual voice notes and returns an advisory draft daily site report (never auto-submits).");

        app.MapPost("/v1/supervisor/projects/{projectId}/daily-reports/ai/voice-draft", DraftVoiceDailyLog)
            .WithName("DraftDailyReportFromVoice")
            .WithTags("Site Supervisor - AI 09 Trilingual Voice Log")
            .WithSummary("AI 09: Register synonym for voice daily-log transcription draft.");

        // AI 10: Chat Translation
        app.MapPost("/v1/projects/{projectId}/chat/threads/{threadId}/ai/translate", TranslateChatMessage)
            .WithName("TranslateChatThreadMessage")
            .WithTags("Active Project - AI 10 Chat Translation")
            .WithSummary("AI 10: Translates project chat messages between English, Tamil, and Sinhala.");

        app.MapPost("/v1/projects/{projectId}/chat/translate", TranslateChatMessageWithoutThread)
            .WithName("TranslateChatMessage")
            .WithTags("Active Project - AI 10 Chat Translation")
            .WithSummary("AI 10: Translates project chat text without thread ID.");

        app.MapPost("/v1/owner/projects/{projectId}/chat/translate", TranslateChatMessageWithoutThread)
            .WithName("OwnerTranslateChatMessage")
            .WithTags("Owner - AI 10 Chat Translation")
            .WithSummary("AI 10: Owner mobile parity translation endpoint.");

        // AI 10: Chat Formalization
        app.MapPost("/v1/projects/{projectId}/chat/threads/{threadId}/ai/formalize", FormalizeChatDraft)
            .WithName("FormalizeChatThreadDraft")
            .WithTags("Active Project - AI 10 Chat Formalization")
            .WithSummary("AI 10: Formalizes informal chat draft notes into polite, professional construction correspondence.");

        app.MapPost("/v1/projects/{projectId}/chat/formalize", FormalizeChatDraftWithoutThread)
            .WithName("FormalizeChatDraft")
            .WithTags("Active Project - AI 10 Chat Formalization")
            .WithSummary("AI 10: Formalizes chat draft notes without thread ID.");

        app.MapPost("/v1/owner/projects/{projectId}/chat/formalize", FormalizeChatDraftWithoutThread)
            .WithName("OwnerFormalizeChatDraft")
            .WithTags("Owner - AI 10 Chat Formalization")
            .WithSummary("AI 10: Owner mobile parity formalization endpoint.");

        // AI 11: Visual Milestone Pre-Check
        app.MapPost("/v1/owner/projects/{projectId}/milestones/{milestoneId}/ai/visual-precheck", VisualMilestonePrecheck)
            .WithName("OwnerVisualMilestonePrecheck")
            .WithTags("Owner - AI 11 Visual Milestone Precheck")
            .WithSummary("AI 11: Owner visual milestone pre-check on published evidence (advisory only, never auto-approves).");

        app.MapPost("/v1/contractor/projects/{projectId}/milestones/{milestoneId}/ai/visual-precheck", VisualMilestonePrecheck)
            .WithName("ContractorVisualMilestonePrecheck")
            .WithTags("Contractor - AI 11 Visual Milestone Precheck")
            .WithSummary("AI 11: Contractor PM visual milestone pre-check before publication.");

        app.MapPost("/v1/projects/{projectId}/milestones/{milestoneId}/ai/visual-precheck", VisualMilestonePrecheck)
            .WithName("ProjectVisualMilestonePrecheck")
            .WithTags("Active Project - AI 11 Visual Milestone Precheck")
            .WithSummary("AI 11: Shared project member visual milestone pre-check.");

        return app;
    }

    private static async Task<IResult> DraftVoiceDailyLog(
        string projectId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        var (actor, error) = await ResolveActorAsync(http, actorFactory, cancellationToken);
        if (actor is null)
        {
            return error ?? Results.Unauthorized();
        }

        var (req, readError) = await ActiveProjectHttpHelpers.ReadJsonAsync<VoiceDailyLogDraftRequest>(http.Request, cancellationToken);
        if (req is null)
        {
            return readError ?? Results.BadRequest(new { error = "invalid-json", message = "Valid JSON payload is required." });
        }

        var result = await aiService.DraftDailyLogFromVoiceAsync(actor, projectId, req, cancellationToken);
        if (!result.Succeeded)
        {
            return MapAiFailure(result.FailureCode, result.ErrorMessage);
        }

        return Results.Ok(result.Value);
    }

    private static async Task<IResult> TranslateChatMessage(
        string projectId,
        string threadId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        return await TranslateInternalAsync(projectId, threadId, http, aiService, actorFactory, cancellationToken);
    }

    private static async Task<IResult> TranslateChatMessageWithoutThread(
        string projectId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        return await TranslateInternalAsync(projectId, null, http, aiService, actorFactory, cancellationToken);
    }

    private static async Task<IResult> TranslateInternalAsync(
        string projectId,
        string? threadId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        var (actor, error) = await ResolveActorAsync(http, actorFactory, cancellationToken);
        if (actor is null)
        {
            return error ?? Results.Unauthorized();
        }

        var (req, readError) = await ActiveProjectHttpHelpers.ReadJsonAsync<TranslateChatMessageRequest>(http.Request, cancellationToken);
        if (req is null)
        {
            return readError ?? Results.BadRequest(new { error = "invalid-json", message = "Valid JSON payload is required." });
        }

        var result = await aiService.TranslateChatMessageAsync(actor, projectId, threadId, req, cancellationToken);
        if (!result.Succeeded)
        {
            return MapAiFailure(result.FailureCode, result.ErrorMessage);
        }

        return Results.Ok(result.Value);
    }

    private static async Task<IResult> FormalizeChatDraft(
        string projectId,
        string threadId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        return await FormalizeInternalAsync(projectId, threadId, http, aiService, actorFactory, cancellationToken);
    }

    private static async Task<IResult> FormalizeChatDraftWithoutThread(
        string projectId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        return await FormalizeInternalAsync(projectId, null, http, aiService, actorFactory, cancellationToken);
    }

    private static async Task<IResult> FormalizeInternalAsync(
        string projectId,
        string? threadId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        var (actor, error) = await ResolveActorAsync(http, actorFactory, cancellationToken);
        if (actor is null)
        {
            return error ?? Results.Unauthorized();
        }

        var (req, readError) = await ActiveProjectHttpHelpers.ReadJsonAsync<FormalizeChatDraftRequest>(http.Request, cancellationToken);
        if (req is null)
        {
            return readError ?? Results.BadRequest(new { error = "invalid-json", message = "Valid JSON payload is required." });
        }

        var result = await aiService.FormalizeChatDraftAsync(actor, projectId, threadId, req, cancellationToken);
        if (!result.Succeeded)
        {
            return MapAiFailure(result.FailureCode, result.ErrorMessage);
        }

        return Results.Ok(result.Value);
    }

    private static async Task<IResult> VisualMilestonePrecheck(
        string projectId,
        string milestoneId,
        HttpContext http,
        ITrilingualFieldAndChatAiService aiService,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        var (actor, error) = await ResolveActorAsync(http, actorFactory, cancellationToken);
        if (actor is null)
        {
            return error ?? Results.Unauthorized();
        }

        var (req, _) = await ActiveProjectHttpHelpers.ReadJsonAsync<VisualMilestonePrecheckRequest>(http.Request, cancellationToken);
        req ??= new VisualMilestonePrecheckRequest();

        var result = await aiService.InspectMilestoneVisualPrecheckAsync(actor, projectId, milestoneId, req, cancellationToken);
        if (!result.Succeeded)
        {
            return MapAiFailure(result.FailureCode, result.ErrorMessage);
        }

        return Results.Ok(result.Value);
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveActorAsync(
        HttpContext http,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken)
    {
        var (actor, error) = await SyntheticActorEndpointGate.ResolveActorAsync(http, actorFactory, cancellationToken);
        if (actor is not null)
        {
            return (actor, null);
        }

        var m2 = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (m2.Actor is not null)
        {
            var domainRole = m2.Actor.Role switch
            {
                BuildZync.Application.Identity.ActorRole.Owner => ActorRole.ProjectOwner,
                BuildZync.Application.Identity.ActorRole.ContractorPm => ActorRole.ContractorPm,
                BuildZync.Application.Identity.ActorRole.SiteSupervisor => ActorRole.SiteSupervisor,
                BuildZync.Application.Identity.ActorRole.PlatformAdmin => ActorRole.PlatformAdmin,
                _ => ActorRole.ProjectOwner
            };

            var parsedUser = ToDeterministicGuid(m2.Actor.UserId);
            var parsedOrg = string.IsNullOrWhiteSpace(m2.Actor.OrganisationId)
                ? (Guid?)null
                : ToDeterministicGuid(m2.Actor.OrganisationId);

            return (new ActorContext(parsedUser, domainRole, parsedOrg, Array.Empty<Guid>(), m2.Actor.MfaVerified), null);
        }

        return (null, error ?? Results.Unauthorized());
    }

    private static Guid ToDeterministicGuid(string rawId)
    {
        var trimmed = rawId.Trim();
        if (Guid.TryParse(trimmed, out var direct))
        {
            return direct;
        }

        var underscoreIndex = trimmed.IndexOf('_');
        if (underscoreIndex > 0 && underscoreIndex < trimmed.Length - 1
            && Guid.TryParse(trimmed[(underscoreIndex + 1)..], out var prefixed))
        {
            return prefixed;
        }

        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(trimmed));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        return new Guid(bytes);
    }

    private static IResult MapAiFailure(string? code, string? message) => code switch
    {
        "not-found" => Results.NotFound(new { error = code, message }),
        "forbidden" => Results.Json(new { error = code, message }, statusCode: StatusCodes.Status403Forbidden),
        "invalid-request" => Results.BadRequest(new { error = code, message }),
        "ai-unavailable" or "ai-provider-failed" => Results.Json(new { error = code, message }, statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => Results.Json(new { error = code ?? "failed", message = message ?? "AI operation could not be completed." }, statusCode: StatusCodes.Status500InternalServerError)
    };
}
