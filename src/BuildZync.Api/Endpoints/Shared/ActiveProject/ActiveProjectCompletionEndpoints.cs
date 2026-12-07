using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.HandoverReviews;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-13 project COMPLETE HTTP (M8-04): Owner-accepted handover + milestone/issue/finance gates.
/// </summary>
public static class ActiveProjectCompletionEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectCompletionEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/projects/{projectId:guid}/complete-readiness",
                GetCompleteReadiness)
            .WithName("GetProjectCompleteReadiness")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("Evaluate COMPLETE gates without mutating (milestone/issue/finance codes).");

        app.MapPost(
                "/v1/projects/{projectId:guid}/complete",
                CompleteProject)
            .WithName("CompleteProject")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("PM/Owner COMPLETE after Owner-accepted handover; no premature COMPLETE.");

        return app;
    }

    private static async Task<IResult> GetCompleteReadiness(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role is not (ActorRole.ContractorPm or ActorRole.ProjectOwner))
            return Forbidden("Only the Contractor PM or Project Owner may inspect COMPLETE readiness.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var evaluation = await EvaluateCompletionPolicyAsync(
            projectId,
            gate.Actor!,
            snapshot,
            services,
            overrideFinalPaymentCleared: null,
            cancellationToken);
        if (evaluation.Error is not null)
            return evaluation.Error;

        var policy = evaluation.Policy!;

        var milestones = ProjectCompletionService.EnsureMilestonesAccepted(policy.MilestoneStatuses);
        var issues = ProjectCompletionService.EnsureNoOpenIssues(policy.IssueStatuses);
        var finance = ProjectCompletionService.EnsureFinanceCleared(policy);

        var blocking = new List<string>();
        if (!milestones.IsSuccess)
            blocking.Add(milestones.Error!.Code);
        if (!issues.IsSuccess)
            blocking.Add(issues.Error!.Code);
        if (!finance.IsSuccess)
            blocking.Add(finance.Error!.Code);

        var detail = blocking.Count == 0
            ? "COMPLETE gates cleared."
            : string.Join("; ", new[]
            {
                milestones.IsSuccess ? null : milestones.Error!.Message,
                issues.IsSuccess ? null : issues.Error!.Message,
                finance.IsSuccess ? null : finance.Error!.Message
            }.Where(m => m is not null));

        return Results.Ok(new ProjectCompleteReadinessDto(
            projectId,
            Ready: blocking.Count == 0,
            MilestonesAccepted: milestones.IsSuccess,
            NoOpenIssues: issues.IsSuccess,
            FinanceCleared: finance.IsSuccess,
            blocking,
            detail));
    }

    private static async Task<IResult> CompleteProject(
        Guid projectId,
        ProjectCompleteRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        ProjectCompletionProjectionPolicy completionPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role is not (ActorRole.ContractorPm or ActorRole.ProjectOwner))
            return Forbidden("Only the Contractor PM or Project Owner may COMPLETE the project.");

        if (request is null || request.HandoverId == Guid.Empty)
            return BadRequest("handoverId is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return Unavailable();

        var package = await workspace.GetAsync(projectId, request.HandoverId, gate.Actor, cancellationToken);
        if (package is null)
            return Results.NotFound();

        var evaluation = await EvaluateCompletionPolicyAsync(
            projectId,
            gate.Actor,
            snapshot,
            services,
            overrideFinalPaymentCleared: request.FinalPaymentCleared,
            cancellationToken);
        if (evaluation.Error is not null)
            return evaluation.Error;

        var completed = ProjectCompletionService.CompleteProject(
            gate.Actor,
            package,
            evaluation.Policy!,
            DateTimeOffset.UtcNow);

        if (!completed.IsSuccess)
            return HandoverFailure(completed.Error!);

        workspace.Save(completed.Value!.FinalHandoverPackage);
        return Results.Ok(completionPolicy.Project(completed.Value));
    }

    private static async Task<(ProjectCompletionPolicySnapshot? Policy, IResult? Error)> EvaluateCompletionPolicyAsync(
        Guid projectId,
        ActorContext actor,
        BuildZync.Contracts.Modules.ActiveProject.ActiveProjectSnapshotDto snapshot,
        IServiceProvider services,
        bool? overrideFinalPaymentCleared,
        CancellationToken cancellationToken)
    {
        var milestoneWorkspace = services.GetService<IMilestoneExecutionWorkspace>();
        var qualityWorkspace = services.GetService<ITaskQualityIssueWorkspace>();
        var claimWorkspace = services.GetService<IClaimWorkspace>();
        var handoverWorkspace = services.GetService<IHandoverWorkspace>();
        if (milestoneWorkspace is null || qualityWorkspace is null || claimWorkspace is null)
            return (null, Unavailable());

        var milestoneIds = snapshot.Milestones.Count > 0
            ? snapshot.Milestones.Select(m => m.MilestoneId).Distinct().ToArray()
            : new[]
            {
                SyntheticFixtureIds.FoundationMilestoneId,
                SyntheticFixtureIds.SuperstructureMilestoneId
            };

        var milestoneStatuses = new List<MilestoneStatus>();
        foreach (var milestoneId in milestoneIds)
        {
            var state = await milestoneWorkspace.GetAsync(projectId, milestoneId, cancellationToken);
            if (state is not null)
                milestoneStatuses.Add(state.Status);
        }

        if (milestoneStatuses.Count == 0)
            milestoneStatuses.Add(MilestoneStatus.InProgress);

        var issueStatuses = qualityWorkspace.ListForProject(projectId)
            .Select(s => s.IssueStatus)
            .DefaultIfEmpty(OwnerIssueStatus.None)
            .ToList();

        var claims = await claimWorkspace.ListAsync(projectId, actor, cancellationToken);
        var claimStatuses = claims.Select(c => c.Status).ToList();
        if (claimStatuses.Count == 0)
            claimStatuses.Add(ClaimStatus.Reconciled);

        var finalPaymentCleared = overrideFinalPaymentCleared ?? false;
        if (!overrideFinalPaymentCleared.HasValue && handoverWorkspace is not null)
        {
            var packages = await handoverWorkspace.ListAsync(projectId, actor, cancellationToken);
            finalPaymentCleared = packages.Any(p =>
                p.Status == HandoverStatus.AcceptedCompleted && p.FinalPaymentCleared);
        }

        return (new ProjectCompletionPolicySnapshot(
            projectId,
            ProjectLifecycleStatus.Handover,
            milestoneStatuses,
            issueStatuses,
            claimStatuses,
            finalPaymentCleared), null);
    }

    private static IResult HandoverFailure(HandoverError error)
    {
        var status = error.Code switch
        {
            HandoverErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            HandoverErrorCode.PrematureComplete => StatusCodes.Status409Conflict,
            HandoverErrorCode.MilestonesNotAccepted => StatusCodes.Status409Conflict,
            HandoverErrorCode.OpenIssuesRemain => StatusCodes.Status409Conflict,
            HandoverErrorCode.FinanceNotCleared => StatusCodes.Status409Conflict,
            HandoverErrorCode.FinalRevisionImmutable => StatusCodes.Status409Conflict,
            HandoverErrorCode.InvalidState => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Project completion rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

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
