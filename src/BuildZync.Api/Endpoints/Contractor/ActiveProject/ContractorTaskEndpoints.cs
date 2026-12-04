using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM quality rectification evidence linking endpoints.
/// </summary>
public static class ContractorTaskEndpoints
{
    public static IEndpointRouteBuilder MapContractorTaskEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/tasks/{taskId:guid}/quality/evidence/rectification",
                LinkRectificationEvidence)
            .WithName("LinkRectificationEvidence")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM/Supervisor links rectification evidence (historical reference preserved).");

        return app;
    }

    private static async Task<IResult> LinkRectificationEvidence(
        Guid projectId,
        Guid taskId,
        QualityEvidenceLinkRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role is not (ActorRole.ContractorPm or ActorRole.SiteSupervisor))
            return ActiveProjectHttpHelpers.Forbidden("Only Contractor PM or Supervisor may link rectification evidence.");

        return await ActiveProjectTaskSharedEndpoints.LinkEvidenceAsync(
            projectId,
            taskId,
            request,
            gate.Actor,
            services,
            ownerInspection: false,
            cancellationToken);
    }
}
