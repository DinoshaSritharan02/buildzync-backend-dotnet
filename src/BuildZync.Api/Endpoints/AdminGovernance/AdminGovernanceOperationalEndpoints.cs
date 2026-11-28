using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Api.Endpoints.AdminGovernance;

/// <summary>
/// Batch-11 Admin governance HTTP: dashboard, users, registry, announcements, settings, audit.
/// Synthetic MFA via fixture actor until Dev1 session/MFA wiring (M7-11).
/// </summary>
public static class AdminGovernanceOperationalEndpoints
{
    public static IEndpointRouteBuilder MapAdminGovernanceOperationalEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/admin/dashboard", GetDashboard)
            .WithName("GetAdminDashboard")
            .WithTags("AdminGovernance")
            .WithSummary("Metadata-only Admin dashboard aggregates (Platform Admin + MFA).");

        app.MapGet("/v1/admin/verification-queue", GetVerificationQueue)
            .WithName("GetAdminVerificationQueue")
            .WithTags("AdminGovernance")
            .WithSummary("Pending verification case count (metadata only â€” no evidence payloads).");

        app.MapGet("/v1/admin/users", ListUsers)
            .WithName("ListAdminUsers")
            .WithTags("AdminGovernance")
            .WithSummary("Admin user directory (account status separate from verification).");

        app.MapGet("/v1/admin/users/{userId:guid}", GetUser)
            .WithName("GetAdminUser")
            .WithTags("AdminGovernance")
            .WithSummary("Admin loads one user directory row (account status separate from verification).");

        app.MapPost("/v1/admin/users/{userId:guid}/suspend", SuspendUser)
            .WithName("SuspendAdminUser")
            .WithTags("AdminGovernance")
            .WithSummary("Suspend a non-self platform user account with reasoned audit.");

        app.MapPost("/v1/admin/users/{userId:guid}/restrict", SuspendUser)
            .WithName("RestrictAdminUser")
            .WithTags("AdminGovernance")
            .WithSummary("Admin sanction synonym of suspend (reasoned audit).");

        app.MapPost("/v1/admin/users/{userId:guid}/reactivate", ReactivateUser)
            .WithName("ReactivateAdminUser")
            .WithTags("AdminGovernance")
            .WithSummary("Reactivate a suspended platform user account with reasoned audit.");

        app.MapGet("/v1/admin/organisations", ListOrganisations)
            .WithName("ListAdminOrganisations")
            .WithTags("AdminGovernance")
            .WithSummary("Admin organisation directory (account status separate from verification).");

        app.MapGet("/v1/admin/organisations/{organisationId:guid}", GetOrganisation)
            .WithName("GetAdminOrganisation")
            .WithTags("AdminGovernance")
            .WithSummary("Admin loads one organisation directory row.");

        app.MapPost("/v1/admin/organisations/{organisationId:guid}/suspend", SuspendOrganisation)
            .WithName("SuspendAdminOrganisation")
            .WithTags("AdminGovernance")
            .WithSummary("Suspend an organisation account with reasoned audit (verification unchanged).");

        app.MapPost("/v1/admin/organisations/{organisationId:guid}/reactivate", ReactivateOrganisation)
            .WithName("ReactivateAdminOrganisation")
            .WithTags("AdminGovernance")
            .WithSummary("Reactivate a suspended organisation account with reasoned audit.");

        app.MapGet("/v1/admin/projects", ListProjects)
            .WithName("ListAdminProjects")
            .WithTags("AdminGovernance")
            .WithSummary("Paged metadata-only project registry (no commercial fields).");

        app.MapGet("/v1/admin/projects/{projectId:guid}", GetProject)
            .WithName("GetAdminProject")
            .WithTags("AdminGovernance")
            .WithSummary("Compliance-safe project metadata detail (no commercial fields).");

        app.MapGet(
                "/v1/admin/projects/{projectId:guid}/compliance-docs",
                ListComplianceDocs)
            .WithName("ListAdminComplianceDocs")
            .WithTags("AdminGovernance")
            .WithSummary("Admin municipal permit / compliance document metadata (no ObjectKeys).");

        app.MapGet("/v1/admin/announcements", ListAnnouncements)
            .WithName("ListAdminAnnouncements")
            .WithTags("AdminGovernance")
            .WithSummary("List platform announcements (metadata summaries).");

        app.MapGet(
                "/v1/admin/announcements/{announcementId:guid}",
                GetAnnouncement)
            .WithName("GetAdminAnnouncement")
            .WithTags("AdminGovernance")
            .WithSummary("Get one announcement metadata summary (no delivery body leak).");

        app.MapPost("/v1/admin/announcements", CreateAnnouncement)
            .WithName("CreateAdminAnnouncement")
            .WithTags("AdminGovernance")
            .WithSummary("Create a platform announcement draft.");

        app.MapPost("/v1/admin/announcements/{announcementId:guid}/configure", ConfigureAnnouncement)
            .WithName("ConfigureAdminAnnouncement")
            .WithTags("AdminGovernance")
            .WithSummary("Configure draft/validated announcement payload before publish.");

        app.MapMethods(
                "/v1/admin/announcements/{announcementId:guid}",
                ["PATCH"],
                ConfigureAnnouncement)
            .WithName("PatchAdminAnnouncement")
            .WithTags("AdminGovernance")
            .WithSummary("Toggle/configure announcement (register synonym of configure).");

        app.MapPost("/v1/admin/announcements/{announcementId:guid}/validate", ValidateAnnouncement)
            .WithName("ValidateAdminAnnouncement")
            .WithTags("AdminGovernance")
            .WithSummary("Validate a draft announcement payload prior to publish.");

        app.MapPost("/v1/admin/announcements/{announcementId:guid}/publish", PublishAnnouncement)
            .WithName("PublishAdminAnnouncement")
            .WithTags("AdminGovernance")
            .WithSummary("Publish a draft/validated announcement (payload freezes; idempotent delivery).");

        app.MapPost("/v1/admin/announcements/{announcementId:guid}/withdraw", WithdrawAnnouncement)
            .WithName("WithdrawAdminAnnouncement")
            .WithTags("AdminGovernance")
            .WithSummary("Withdraw a published/queued announcement; payload stays frozen.");

        app.MapGet(
                "/v1/admin/announcements/{announcementId:guid}/delivery-attempts",
                ListAnnouncementDeliveries)
            .WithName("ListAdminAnnouncementDeliveries")
            .WithTags("AdminGovernance")
            .WithSummary("List delivery attempts for an announcement payload version.");

        app.MapGet(
                "/v1/admin/announcements/{announcementId:guid}/delivery",
                ListAnnouncementDeliveries)
            .WithName("GetAdminAnnouncementDelivery")
            .WithTags("AdminGovernance")
            .WithSummary("Delivery aggregate view (register synonym of delivery-attempts).");

        app.MapPost(
                "/v1/admin/announcements/{announcementId:guid}/delivery-attempts/{attemptId:guid}/retry",
                RetryAnnouncementDelivery)
            .WithName("RetryAdminAnnouncementDelivery")
            .WithTags("AdminGovernance")
            .WithSummary("Retry or acknowledge a delivery attempt; Sent/Delivered retries are no-ops.");

        app.MapGet("/v1/admin/settings", ListSettings)
            .WithName("ListAdminSettings")
            .WithTags("AdminGovernance")
            .WithSummary("List versioned Admin operational settings.");

        app.MapPost("/v1/admin/settings", UpsertSetting)
            .WithName("UpsertAdminSetting")
            .WithTags("AdminGovernance")
            .WithSummary("Create or update an Admin operational setting (exact row version on update).");

        app.MapMethods(
                "/v1/admin/settings/{settingKey}",
                ["PATCH"],
                PatchSettingByKey)
            .WithName("PatchAdminSetting")
            .WithTags("AdminGovernance")
            .WithSummary("Update allowlisted setting by key (register synonym of settings upsert).");

        app.MapPost("/v1/admin/settings/{settingKey}/deactivate", DeactivateSetting)
            .WithName("DeactivateAdminSetting")
            .WithTags("AdminGovernance")
            .WithSummary("Deactivate an Admin operational setting (exact row version).");

        app.MapPost(
                "/v1/admin/announcements/{announcementId:guid}/delivery-aggregate",
                MarkAnnouncementDeliveryAggregate)
            .WithName("MarkAdminAnnouncementDeliveryAggregate")
            .WithTags("AdminGovernance")
            .WithSummary("Recompute announcement delivery aggregate status from attempt rows.");

        app.MapGet("/v1/admin/audit", ListAudit)
            .WithName("ListAdminAudit")
            .WithTags("AdminGovernance")
            .WithSummary("Immutable Admin audit history (append-only).");

        app.MapGet("/v1/admin/audit/{eventId:guid}", GetAuditEvent)
            .WithName("GetAdminAuditEvent")
            .WithTags("AdminGovernance")
            .WithSummary("Load one immutable Admin audit event by id (metadata only).");

        // /v1/admin/audit-logs is owned by MapAdminVerificationAndAuditEndpoints (EF ledger).

        return app;
    }

    private static async Task<IResult> GetDashboard(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminMetadataProjectionPolicy metadataPolicy,
        IServiceProvider services,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        if (httpContext.User?.Identity?.IsAuthenticated == true)
        {
            return await AdminPlatformDirectoryEndpoints.GetPostgresDashboardAsync(
                httpContext, actorFactory, db, cancellationToken);
        }

        var gate = AdminGovernanceHttp.ResolveAdminWorkspace(httpContext, actorFactory, services);
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var projects = await gate.Workspace!.ListProjectsAsync(cancellationToken);
        var users = await gate.Workspace.ListUsersAsync(cancellationToken);
        var nonAdmin = users.Count(u => u.PlatformRole != ActorRole.PlatformAdmin);

        var built = AdminProjectRegistryService.BuildDashboard(
            gate.Actor!,
            projects,
            nonAdmin,
            gate.Workspace.PendingVerificationCases,
            gate.Workspace.ReportingPeriod);

        if (!built.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(built.Error!);

        return Results.Ok(metadataPolicy.ProjectDashboard(gate.Actor!, built.Value!));
    }

    private static async Task<IResult> GetVerificationQueue(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        await Task.CompletedTask;
        return Results.Ok(new AdminVerificationQueueDto(
            gate.Workspace!.PendingVerificationCases,
            gate.Workspace.ReportingPeriod));
    }

    private static async Task<IResult> ListUsers(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        if (httpContext.User?.Identity?.IsAuthenticated == true)
        {
            return await AdminPlatformDirectoryEndpoints.ListPostgresUsersAsync(
                httpContext, actorFactory, db, cancellationToken);
        }

        var gate = AdminGovernanceHttp.ResolveAdminWorkspace(httpContext, actorFactory, services);
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var users = await gate.Workspace!.ListUsersAsync(cancellationToken);
        var payload = users.Select(u => userOrgPolicy.ProjectUser(gate.Actor!, u)).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> GetUser(
        Guid userId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var user = await gate.Workspace!.GetUserAsync(userId, cancellationToken);
        return user is null
            ? Results.NotFound()
            : Results.Ok(userOrgPolicy.ProjectUser(gate.Actor!, user));
    }

    private static async Task<IResult> SuspendUser(
        Guid userId,
        AdminAccountRestrictionRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
            return AdminGovernanceHttp.BadRequest("reason and expectedRowVersion are required.");

        var target = await gate.Workspace!.GetUserAsync(userId, cancellationToken);
        if (target is null)
            return Results.NotFound();

        var result = AdminUserOrgGovernanceService.SuspendUser(
            gate.Actor!,
            target,
            request.Reason,
            DateTimeOffset.UtcNow,
            request.ExpectedRowVersion);

        if (!result.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(result.Error!);

        gate.Workspace.SaveUser(result.Value!.Account);
        gate.Workspace.AppendAudit(result.Value.AuditEvent);
        return Results.Ok(userOrgPolicy.ProjectUser(gate.Actor!, result.Value.Account));
    }

    private static async Task<IResult> ReactivateUser(
        Guid userId,
        AdminAccountRestrictionRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
            return AdminGovernanceHttp.BadRequest("reason and expectedRowVersion are required.");

        var target = await gate.Workspace!.GetUserAsync(userId, cancellationToken);
        if (target is null)
            return Results.NotFound();

        var result = AdminUserOrgGovernanceService.ReactivateUser(
            gate.Actor!,
            target,
            request.Reason,
            DateTimeOffset.UtcNow,
            request.ExpectedRowVersion);

        if (!result.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(result.Error!);

        gate.Workspace.SaveUser(result.Value!.Account);
        gate.Workspace.AppendAudit(result.Value.AuditEvent);
        return Results.Ok(userOrgPolicy.ProjectUser(gate.Actor!, result.Value.Account));
    }

    private static async Task<IResult> ListOrganisations(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var orgs = await gate.Workspace!.ListOrganisationsAsync(cancellationToken);
        var payload = orgs.Select(o => userOrgPolicy.ProjectOrganisation(gate.Actor!, o)).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> GetOrganisation(
        Guid organisationId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var org = await gate.Workspace!.GetOrganisationAsync(organisationId, cancellationToken);
        return org is null
            ? Results.NotFound()
            : Results.Ok(userOrgPolicy.ProjectOrganisation(gate.Actor!, org));
    }

    private static async Task<IResult> SuspendOrganisation(
        Guid organisationId,
        AdminAccountRestrictionRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
            return AdminGovernanceHttp.BadRequest("reason and expectedRowVersion are required.");

        var target = await gate.Workspace!.GetOrganisationAsync(organisationId, cancellationToken);
        if (target is null)
            return Results.NotFound();

        var result = AdminUserOrgGovernanceService.SuspendOrganisation(
            gate.Actor!,
            target,
            request.Reason,
            DateTimeOffset.UtcNow,
            request.ExpectedRowVersion);

        if (!result.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(result.Error!);

        gate.Workspace.SaveOrganisation(result.Value!.Organisation);
        gate.Workspace.AppendAudit(result.Value.AuditEvent);
        return Results.Ok(userOrgPolicy.ProjectOrganisation(gate.Actor!, result.Value.Organisation));
    }

    private static async Task<IResult> ReactivateOrganisation(
        Guid organisationId,
        AdminAccountRestrictionRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminUserOrgProjectionPolicy userOrgPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
            return AdminGovernanceHttp.BadRequest("reason and expectedRowVersion are required.");

        var target = await gate.Workspace!.GetOrganisationAsync(organisationId, cancellationToken);
        if (target is null)
            return Results.NotFound();

        var result = AdminUserOrgGovernanceService.ReactivateOrganisation(
            gate.Actor!,
            target,
            request.Reason,
            DateTimeOffset.UtcNow,
            request.ExpectedRowVersion);

        if (!result.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(result.Error!);

        gate.Workspace.SaveOrganisation(result.Value!.Organisation);
        gate.Workspace.AppendAudit(result.Value.AuditEvent);
        return Results.Ok(userOrgPolicy.ProjectOrganisation(gate.Actor!, result.Value.Organisation));
    }

    private static async Task<IResult> ListProjects(
        string? district,
        string? lifecycleStatus,
        string? searchText,
        int? page,
        int? pageSize,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminMetadataProjectionPolicy metadataPolicy,
        IServiceProvider services,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        if (httpContext.User?.Identity?.IsAuthenticated == true)
        {
            return await AdminPlatformDirectoryEndpoints.ListPostgresProjectsAsync(
                httpContext, actorFactory, db, cancellationToken);
        }

        var gate = AdminGovernanceHttp.ResolveAdminWorkspace(httpContext, actorFactory, services);
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        ProjectLifecycleStatus? lifecycle = null;
        if (!string.IsNullOrWhiteSpace(lifecycleStatus))
        {
            if (!Enum.TryParse(lifecycleStatus, ignoreCase: true, out ProjectLifecycleStatus parsed))
                return AdminGovernanceHttp.BadRequest($"Unknown lifecycleStatus '{lifecycleStatus}'.");
            lifecycle = parsed;
        }

        var source = await gate.Workspace!.ListProjectsAsync(cancellationToken);
        var query = new AdminProjectRegistryQuery(
            district,
            lifecycle,
            searchText,
            page ?? 1,
            pageSize ?? AdminProjectRegistryService.DefaultPageSize);

        var searched = AdminProjectRegistryService.Search(gate.Actor!, source, query);
        if (!searched.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(searched.Error!);

        return Results.Ok(metadataPolicy.ProjectRegistryPage(gate.Actor!, searched.Value!));
    }

    private static async Task<IResult> GetProject(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminMetadataProjectionPolicy metadataPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var source = await gate.Workspace!.ListProjectsAsync(cancellationToken);
        var match = source.FirstOrDefault(p => p.ProjectId == projectId);
        return match is null
            ? Results.NotFound()
            : Results.Ok(metadataPolicy.ProjectRegistryItem(gate.Actor!, match));
    }

    private static async Task<IResult> ListComplianceDocs(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var projects = await gate.Workspace!.ListProjectsAsync(cancellationToken);
        if (projects.All(p => p.ProjectId != projectId))
            return Results.NotFound();

        var documents = services.GetService<IDocumentWorkspace>();
        if (documents is null)
        {
            return Results.Json(
                new
                {
                    title = "Service Unavailable",
                    status = StatusCodes.Status503ServiceUnavailable,
                    detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var rows = await documents.ListForProjectAsync(projectId, cancellationToken);
        var payload = rows
            .Where(r => r.Document.Category == DocumentCategory.MunicipalPermit)
            .Where(r => r.Document.Status != DocumentLifecycleStatus.Void)
            .Select(r => new AdminComplianceDocumentDto(
                r.Document.Id,
                r.Document.ProjectId,
                r.Document.Title,
                r.Document.DocCode,
                r.Document.Category.ToString(),
                r.Document.Status.ToString(),
                r.Document.OwnerPublicationStatus.ToString(),
                r.Document.CurrentRevisionLabel))
            .ToList();

        return Results.Ok(payload);
    }

    private static async Task<IResult> ListAnnouncements(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        if (httpContext.User?.Identity?.IsAuthenticated == true)
        {
            return await AdminPlatformDirectoryEndpoints.ListPostgresAnnouncementsSnapshotAsync(
                httpContext, actorFactory, db, cancellationToken);
        }

        var gate = AdminGovernanceHttp.ResolveAdminWorkspace(httpContext, actorFactory, services);
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var items = await gate.Workspace!.ListAnnouncementsAsync(cancellationToken);
        var payload = items.Select(a => announcementPolicy.ProjectSummary(gate.Actor!, a)).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> GetAnnouncement(
        Guid announcementId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        return Results.Ok(announcementPolicy.ProjectSummary(gate.Actor!, announcement));
    }

    private static async Task<IResult> CreateAnnouncement(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        if (httpContext.User?.Identity?.IsAuthenticated == true)
        {
            return await AdminPlatformDirectoryEndpoints.CreatePostgresAnnouncementAsync(
                httpContext, actorFactory, db, cancellationToken);
        }

        var request = await httpContext.Request.ReadFromJsonAsync<AdminAnnouncementCreateRequest>(cancellationToken);
        var gate = AdminGovernanceHttp.ResolveAdminWorkspace(
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.Title) ||
            string.IsNullOrWhiteSpace(request.Body))
        {
            return AdminGovernanceHttp.BadRequest("title and body are required.");
        }

        if (!Enum.TryParse<AnnouncementAudienceScope>(request.Audience, ignoreCase: true, out var audience))
            return AdminGovernanceHttp.BadRequest($"Unknown audience '{request.Audience}'.");

        var created = AdminAnnouncementService.CreateDraft(
            gate.Actor!,
            request.Title,
            request.Body,
            audience,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(created.Error!);

        gate.Workspace!.SaveAnnouncement(created.Value!);
        await Task.CompletedTask;
        return Results.Ok(announcementPolicy.ProjectSummary(gate.Actor!, created.Value!));
    }

    private static async Task<IResult> ConfigureAnnouncement(
        Guid announcementId,
        AdminAnnouncementConfigureRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        AnnouncementAudienceScope? audience = null;
        if (!string.IsNullOrWhiteSpace(request?.Audience))
        {
            if (!Enum.TryParse<AnnouncementAudienceScope>(request.Audience, ignoreCase: true, out var parsed))
                return AdminGovernanceHttp.BadRequest($"Unknown audience '{request.Audience}'.");
            audience = parsed;
        }

        var configured = AdminAnnouncementService.ConfigureDraft(
            gate.Actor!,
            announcement,
            request?.Title,
            request?.Body,
            audience,
            DateTimeOffset.UtcNow);

        if (!configured.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(configured.Error!);

        gate.Workspace.SaveAnnouncement(configured.Value!.Announcement);
        gate.Workspace.AppendAudit(configured.Value.Audit);
        return Results.Ok(announcementPolicy.ProjectSummary(gate.Actor!, configured.Value.Announcement));
    }

    private static async Task<IResult> ValidateAnnouncement(
        Guid announcementId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        var validated = AdminAnnouncementService.Validate(
            gate.Actor!,
            announcement,
            DateTimeOffset.UtcNow);

        if (!validated.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(validated.Error!);

        gate.Workspace.SaveAnnouncement(validated.Value!.Announcement);
        gate.Workspace.AppendAudit(validated.Value.Audit);
        return Results.Ok(announcementPolicy.ProjectSummary(gate.Actor!, validated.Value.Announcement));
    }

    private static async Task<IResult> PublishAnnouncement(
        Guid announcementId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        var existing = await gate.Workspace.ListDeliveryAttemptsAsync(announcementId, cancellationToken);
        var published = AdminAnnouncementService.Publish(
            gate.Actor!,
            announcement,
            DateTimeOffset.UtcNow,
            existing);

        if (!published.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(published.Error!);

        gate.Workspace.SaveAnnouncement(published.Value!.Announcement);
        foreach (var attempt in published.Value.DeliveryAttempts)
            gate.Workspace.SaveDeliveryAttempt(attempt);
        gate.Workspace.AppendAudit(published.Value.AuditEvent);

        return Results.Ok(announcementPolicy.ProjectSummary(gate.Actor!, published.Value.Announcement));
    }

    private static async Task<IResult> WithdrawAnnouncement(
        Guid announcementId,
        AdminAnnouncementWithdrawRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
            return AdminGovernanceHttp.BadRequest("reason is required.");

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        var withdrawn = AdminAnnouncementService.ModerateWithdraw(
            gate.Actor!,
            announcement,
            request.Reason,
            DateTimeOffset.UtcNow);

        if (!withdrawn.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(withdrawn.Error!);

        gate.Workspace.SaveAnnouncement(withdrawn.Value!.Announcement);
        gate.Workspace.AppendAudit(withdrawn.Value.AuditEvent);
        return Results.Ok(announcementPolicy.ProjectSummary(gate.Actor!, withdrawn.Value.Announcement));
    }

    private static async Task<IResult> ListAnnouncementDeliveries(
        Guid announcementId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        var attempts = await gate.Workspace.ListDeliveryAttemptsAsync(announcementId, cancellationToken);
        return Results.Ok(attempts.Select(ToDeliveryDto).ToList());
    }

    private static async Task<IResult> RetryAnnouncementDelivery(
        Guid announcementId,
        Guid attemptId,
        AdminAnnouncementDeliveryRetryRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null)
            return AdminGovernanceHttp.BadRequest("Request body is required.");

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        var attempts = await gate.Workspace.ListDeliveryAttemptsAsync(announcementId, cancellationToken);
        var attempt = attempts.FirstOrDefault(a => a.Id == attemptId);
        if (attempt is null)
            return Results.NotFound();

        var retried = AdminAnnouncementService.RetryDelivery(
            gate.Actor!,
            announcement,
            attempt,
            request.DeliverySucceeded,
            DateTimeOffset.UtcNow,
            request.ErrorCode);

        if (!retried.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(retried.Error!);

        gate.Workspace.SaveAnnouncement(retried.Value!.Announcement);
        gate.Workspace.SaveDeliveryAttempt(retried.Value.Attempt);
        if (retried.Value.AuditEvent is not null)
            gate.Workspace.AppendAudit(retried.Value.AuditEvent);

        return Results.Ok(ToDeliveryDto(retried.Value.Attempt));
    }

    private static AdminAnnouncementDeliveryAttemptDto ToDeliveryDto(AnnouncementDeliveryAttempt a) =>
        new(
            a.Id,
            a.AnnouncementId,
            a.PayloadVersion,
            a.Channel.ToString(),
            a.IdempotencyKey,
            a.Status.ToString(),
            a.AttemptNo,
            a.LastErrorCode,
            a.QueuedAt,
            a.LastAttemptedAt,
            a.NextRetryAt);

    private static async Task<IResult> ListSettings(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminSettingsProjectionPolicy settingsPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var settings = await gate.Workspace!.ListSettingsAsync(cancellationToken);
        var payload = settings.Select(s => settingsPolicy.Project(gate.Actor!, s)).ToList();
        return Results.Ok(payload);
    }

    private static Task<IResult> PatchSettingByKey(
        string settingKey,
        AdminSettingUpsertRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminSettingsProjectionPolicy settingsPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var body = request is null
            ? null
            : request with { SettingKey = settingKey };
        return UpsertSetting(body, httpContext, actorFactory, settingsPolicy, services, cancellationToken);
    }

    private static async Task<IResult> UpsertSetting(
        AdminSettingUpsertRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminSettingsProjectionPolicy settingsPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.SettingKey) ||
            string.IsNullOrWhiteSpace(request.ValueText) ||
            string.IsNullOrWhiteSpace(request.Kind))
        {
            return AdminGovernanceHttp.BadRequest("settingKey, kind and valueText are required.");
        }

        if (!Enum.TryParse<AdminSettingKind>(request.Kind, ignoreCase: true, out var kind))
            return AdminGovernanceHttp.BadRequest($"Unknown setting kind '{request.Kind}'.");

        var existing = await gate.Workspace!.GetSettingByKeyAsync(request.SettingKey, cancellationToken);
        AdminGovernanceResult<AdminSettingsEditResult> edited;

        if (existing is null)
        {
            edited = AdminSettingsService.Create(
                gate.Actor!,
                request.SettingKey,
                kind,
                request.ValueText,
                DateTimeOffset.UtcNow);
        }
        else
        {
            if (request.ExpectedRowVersion is not long expected)
            {
                return AdminGovernanceHttp.BadRequest(
                    "expectedRowVersion is required when updating an existing setting.");
            }

            edited = AdminSettingsService.Update(
                gate.Actor!,
                existing,
                expected,
                request.ValueText,
                DateTimeOffset.UtcNow);
        }

        if (!edited.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(edited.Error!);

        gate.Workspace.SaveSetting(edited.Value!.Setting);
        gate.Workspace.AppendAudit(edited.Value.AuditEvent);
        return Results.Ok(settingsPolicy.Project(gate.Actor!, edited.Value.Setting));
    }

    private static async Task<IResult> DeactivateSetting(
        string settingKey,
        AdminSettingDeactivateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminSettingsProjectionPolicy settingsPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        if (request is null)
            return AdminGovernanceHttp.BadRequest("expectedRowVersion is required.");

        var existing = await gate.Workspace!.GetSettingByKeyAsync(settingKey, cancellationToken);
        if (existing is null)
            return Results.NotFound();

        var deactivated = AdminSettingsService.Deactivate(
            gate.Actor!,
            existing,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!deactivated.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(deactivated.Error!);

        gate.Workspace.SaveSetting(deactivated.Value!.Setting);
        gate.Workspace.AppendAudit(deactivated.Value.AuditEvent);
        return Results.Ok(settingsPolicy.Project(gate.Actor!, deactivated.Value.Setting));
    }

    private static async Task<IResult> MarkAnnouncementDeliveryAggregate(
        Guid announcementId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(
            httpContext, actorFactory, services, requireWrite: true);
        if (gate.Error is not null)
            return gate.Error;

        var announcement = await gate.Workspace!.GetAnnouncementAsync(announcementId, cancellationToken);
        if (announcement is null)
            return Results.NotFound();

        var attempts = await gate.Workspace.ListDeliveryAttemptsAsync(announcementId, cancellationToken);
        var aggregated = AdminAnnouncementService.MarkDeliveryAggregate(
            gate.Actor!,
            announcement,
            attempts);

        if (!aggregated.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(aggregated.Error!);

        gate.Workspace.SaveAnnouncement(aggregated.Value!);
        return Results.Ok(announcementPolicy.ProjectSummary(gate.Actor!, aggregated.Value!));
    }

    private static async Task<IResult> ListAudit(
        Guid? subjectId,
        string? category,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        AdminAuditCategory? parsedCategory = null;
        if (!string.IsNullOrWhiteSpace(category))
        {
            if (!Enum.TryParse(category, ignoreCase: true, out AdminAuditCategory cat))
                return AdminGovernanceHttp.BadRequest($"Unknown audit category '{category}'.");
            parsedCategory = cat;
        }

        var stored = await gate.Workspace!.ListAuditAsync(subjectId, parsedCategory, cancellationToken);
        var viewed = AdminAuditViewService.ListImmutableHistory(
            gate.Actor!,
            stored,
            subjectId,
            parsedCategory);

        if (!viewed.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(viewed.Error!);

        return Results.Ok(announcementPolicy.ProjectAuditHistory(gate.Actor!, viewed.Value!));
    }

    private static async Task<IResult> GetAuditEvent(
        Guid eventId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        AdminAnnouncementProjectionPolicy announcementPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await AdminGovernanceHttp.ResolveAdminWorkspaceAsync(httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var stored = await gate.Workspace!.ListAuditAsync(subjectId: null, category: null, cancellationToken);
        var match = stored.FirstOrDefault(e => e.Id == eventId);
        if (match is null)
            return Results.NotFound();

        var viewed = AdminAuditViewService.ListImmutableHistory(
            gate.Actor!,
            [match],
            subjectId: null,
            category: null);
        if (!viewed.IsSuccess)
            return AdminGovernanceHttp.DomainFailure(viewed.Error!);

        var projected = announcementPolicy.ProjectAuditHistory(gate.Actor!, viewed.Value!);
        return projected.Count == 0 ? Results.NotFound() : Results.Ok(projected[0]);
    }
}
