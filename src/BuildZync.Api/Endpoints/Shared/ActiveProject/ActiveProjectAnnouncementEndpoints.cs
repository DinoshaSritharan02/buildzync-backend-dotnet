using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>Batch-26 actor-facing active platform announcements.</summary>
public static class ActiveProjectAnnouncementEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectAnnouncementEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/announcements/active", ListActiveAnnouncements)
            .WithName("ListActiveAnnouncements")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Retrieve currently active platform announcements for the caller audience.");

        return app;
    }

    private static async Task<IResult> ListActiveAnnouncements(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        var workspace = services.GetService<IAdminGovernanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var announcements = await workspace.ListAnnouncementsAsync(cancellationToken);
        var payload = announcements
            .Where(IsActive)
            .Where(a => AudienceAllows(a.Audience, actorGate.Actor!.Role))
            .OrderByDescending(a => a.PublishedAt ?? a.CreatedAt)
            .Select(a => new ActiveAnnouncementDto(
                a.Id,
                a.Title,
                a.Body,
                a.Audience.ToString(),
                a.Status.ToString(),
                a.PublishedAt))
            .ToList();

        return Results.Ok(payload);
    }

    private static bool IsActive(PlatformAnnouncement announcement) =>
        announcement.Status is AnnouncementStatus.Published
            or AnnouncementStatus.DeliveryQueued
            or AnnouncementStatus.Delivered
            or AnnouncementStatus.PartialFailure;

    private static bool AudienceAllows(AnnouncementAudienceScope audience, ActorRole role) =>
        audience switch
        {
            AnnouncementAudienceScope.AllEligibleUsers => true,
            AnnouncementAudienceScope.OwnersOnly => role == ActorRole.ProjectOwner,
            AnnouncementAudienceScope.ContractorsOnly =>
                role is ActorRole.ContractorPm or ActorRole.SiteSupervisor,
            AnnouncementAudienceScope.PlatformStaff => role == ActorRole.PlatformAdmin,
            _ => false
        };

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
