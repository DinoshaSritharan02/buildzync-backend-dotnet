using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.ActiveProject;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Active Project module summary routes backed by live PostgreSQL workspaces and real session/fixture actor resolution.
/// </summary>
public static class ActiveProjectEndpointExtensions
{
    public static IEndpointRouteBuilder MapActiveProjectSkeletonEndpoints(this IEndpointRouteBuilder app)
    {
        var active = app.MapGroup("/v1/active")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithDescription($"Active Project modules: {string.Join(", ", ActiveProjectModuleCatalog.ModuleNames)}");

        active.MapGet("/modules", () => Results.Ok(new
            {
                owner = ActiveProjectModuleCatalog.OwnerDeveloper,
                modules = ActiveProjectModuleCatalog.ModuleNames,
                maturity = "LIVE_DB_BACKED",
                note = "All Active Project module routes are backed by PostgreSQL workspaces."
            }))
            .WithName("ListActiveProjectModules");

        active.MapGet("/projects/{projectId:guid}/planning", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, ct);
            if (snapshot is null) return Results.NotFound();
            return Results.Ok(new
            {
                projectId = snapshot.ProjectId,
                milestoneCount = snapshot.Milestones.Count,
                reportedProgressPercent = snapshot.ReportedProgressPercent,
                publishedProgressPercent = snapshot.PublishedProgressPercent,
                ownerAcceptedProgressPercent = snapshot.OwnerAcceptedProgressPercent,
                milestones = snapshot.Milestones
            });
        }).WithName("GetPlanningSummary");

        active.MapGet("/projects/{projectId:guid}/field-operations", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var reports = await services.GetRequiredService<IDailyReportWorkspace>().ListAsync(projectId, gate.Actor!, ct);
            var attendance = await services.GetRequiredService<IAttendanceWorkspace>().ListAttendanceAsync(projectId, null, gate.Actor!, ct);
            return Results.Ok(new { projectId, dailyReportCount = reports.Count, attendanceCount = attendance.Count });
        }).WithName("GetFieldOperationsSummary");

        active.MapGet("/projects/{projectId:guid}/procurement", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var workspace = services.GetRequiredService<IProcurementWorkspace>();
            var requests = await workspace.ListRequestsAsync(projectId, gate.Actor!, ct);
            var purchaseOrders = await workspace.ListPurchaseOrdersAsync(projectId, gate.Actor!, ct);
            var receipts = await workspace.ListReceiptsAsync(projectId, gate.Actor!, ct);
            return Results.Ok(new
            {
                projectId,
                materialRequestCount = requests.Count,
                purchaseOrderCount = purchaseOrders.Count,
                receiptCount = receipts.Count
            });
        }).WithName("GetProcurementSummary");

        active.MapGet("/projects/{projectId:guid}/documents", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var docs = await services.GetRequiredService<IDocumentWorkspace>().ListAsync(projectId, gate.Actor!, ct);
            return Results.Ok(new { projectId, documentCount = docs.Count });
        }).WithName("GetDocumentsSummary");

        active.MapGet("/projects/{projectId:guid}/finance", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var claims = await services.GetRequiredService<IClaimWorkspace>().ListAsync(projectId, gate.Actor!, ct);
            var events = await services.GetRequiredService<IPaymentProofWorkspace>().ListEventsForProjectAsync(projectId, ct);
            return Results.Ok(new { projectId, claimCount = claims.Count, paymentEventCount = events.Count });
        }).WithName("GetFinanceSummary");

        active.MapGet("/projects/{projectId:guid}/variations", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var workspace = services.GetRequiredService<IVariationWorkspace>();
            var variations = await workspace.ListAsync(projectId, gate.Actor!, ct);
            var adjustments = await workspace.ListAdjustmentsAsync(projectId, ct);
            return Results.Ok(new { projectId, variationCount = variations.Count, adjustmentCount = adjustments.Count });
        }).WithName("GetVariationsSummary");

        active.MapGet("/projects/{projectId:guid}/handover", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var handovers = await services.GetRequiredService<IHandoverWorkspace>().ListAsync(projectId, gate.Actor!, ct);
            return Results.Ok(new { projectId, handoverPackageCount = handovers.Count });
        }).WithName("GetHandoverSummary");

        active.MapGet("/projects/{projectId:guid}/communications", async (
            Guid projectId,
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            CancellationToken ct) =>
        {
            var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(httpContext, actorFactory, services, ct);
            if (gate.Error is not null) return gate.Error;
            var workspace = services.GetRequiredService<IChatWorkspace>();
            var threads = await workspace.ListThreadsAsync(projectId, gate.Actor!, ct);
            var outbox = await workspace.ListOutboxAsync(projectId, ct);
            return Results.Ok(new { projectId, threadCount = threads.Count, outboxCount = outbox.Count });
        }).WithName("GetCommunicationsSummary");

        return app;
    }
}
