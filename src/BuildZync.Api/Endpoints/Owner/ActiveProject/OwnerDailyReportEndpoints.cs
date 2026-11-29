using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.FieldOperations;
using BuildZync.Domain.Common;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner published evidence projection endpoints under Active Project.
/// </summary>
public static class OwnerDailyReportEndpoints
{
    public static IEndpointRouteBuilder MapOwnerDailyReportEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/published-evidence",
                ListOwnerPublishedEvidence)
            .WithName("ListOwnerPublishedEvidence")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner published evidence only — unpublished media never appears; no object keys.");

        return app;
    }

    private static async Task<IResult> ListOwnerPublishedEvidence(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the project Owner may use Owner published evidence projections.");

        var evidenceClient = services.GetService<IOwnerPublishedEvidenceReadClient>();
        if (evidenceClient is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var sources = await evidenceClient.ListAsync(projectId, gate.Actor, cancellationToken);
        var projected = ownerPolicy.ProjectEvidenceList(gate.Actor, sources);
        return Results.Ok(projected);
    }
}
