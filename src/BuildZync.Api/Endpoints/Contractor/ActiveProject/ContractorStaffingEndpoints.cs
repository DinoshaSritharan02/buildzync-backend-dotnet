using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Staffing;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-12/14 staffing HTTP: supervisor project grants + invite lifecycle (M4-03).
/// </summary>
public static class ActiveProjectStaffingEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectStaffingEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/staff-assignments",
                ListAssignments)
            .WithName("ListStaffAssignments")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("List SiteSupervisor project grants for the PM organisation.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/staff-assignments/{assignmentId:guid}",
                GetAssignment)
            .WithName("GetStaffAssignment")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Get one staff assignment (active vs revoked).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/staff-assignments",
                AssignStaff)
            .WithName("AssignStaffToProject")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM grants SiteSupervisor access to a project.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/staff-assignments/{assignmentId:guid}/revoke",
                RevokeAssignment)
            .WithName("RevokeStaffAssignment")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM immediately revokes a live SiteSupervisor project grant.");

        app.MapPost("/v1/contractor/staff-invites", CreateInvite)
            .WithName("CreateStaffInvite")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM creates a SiteSupervisor invitation (opaque token hash; no login issued).");

        app.MapGet("/v1/contractor/staff-invites", ListInvites)
            .WithName("ListStaffInvites")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("List organisation staff invitations (never returns raw tokens).");

        app.MapPost("/v1/contractor/staff-invites/{invitationId:guid}/accept", AcceptInvite)
            .WithName("AcceptStaffInvite")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Accept a pending SiteSupervisor invitation (no account provisioning).");

        app.MapPost("/v1/contractor/staff-invites/{invitationId:guid}/revoke", RevokeInvite)
            .WithName("RevokeStaffInvite")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM revokes a pending invitation (accepted invites cannot be revoked).");

        app.MapPost("/v1/contractor/staff-invites/{invitationId:guid}/expire", ExpireInvite)
            .WithName("ExpireStaffInvite")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Mark a pending invitation Expired when past ExpiresAt (cron-shaped).");

        return app;
    }

    private static async Task<IResult> ListAssignments(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = ResolvePmProject(httpContext, actorFactory, services, projectId, cancellationToken);
        var resolved = await gate;
        if (resolved.Error is not null)
            return resolved.Error;

        var rows = await resolved.Workspace!.ListAssignmentsAsync(
            resolved.OrgId, projectId, cancellationToken);
        return Results.Ok(rows.Select(ToDto).ToList());
    }

    private static async Task<IResult> GetAssignment(
        Guid projectId,
        Guid assignmentId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var resolved = await ResolvePmProject(httpContext, actorFactory, services, projectId, cancellationToken);
        if (resolved.Error is not null)
            return resolved.Error;

        var assignment = await resolved.Workspace!.GetAssignmentAsync(assignmentId, cancellationToken);
        if (assignment is null ||
            assignment.ProjectId != projectId ||
            assignment.OrganisationId != resolved.OrgId)
        {
            return Results.NotFound();
        }

        return Results.Ok(ToDto(assignment));
    }

    private static async Task<IResult> AssignStaff(
        Guid projectId,
        StaffAssignRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var resolved = await ResolvePmProject(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (resolved.Error is not null)
            return resolved.Error;

        if (request is null || request.UserId == Guid.Empty)
            return BadRequest("userId is required.");

        if (!Enum.TryParse<StaffAssignedRole>(request.AssignedRole, ignoreCase: true, out var role))
            return BadRequest($"Unknown assignedRole '{request.AssignedRole}'.");

        var db = services.GetService<BuildZyncDbContext>();
        if (db is not null && resolved.Workspace is not BuildZync.Application.TestSupport.InMemoryStaffingWorkspace)
        {
            var dbUserId = await DbIdCodec.ResolveUserIdAsync(db, request.UserId, cancellationToken);
            var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, resolved.OrgId, cancellationToken);
            if (dbUserId is null || dbOrgId is null)
                return Results.NotFound(new { error = "Target user or organisation not found." });

            var targetUser = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == dbUserId, cancellationToken);
            if (targetUser is null || targetUser.AccountState != AccountStates.Active)
                return BadRequest("Target user account must be Active.");

            if (targetUser.AccountCategory is not (AccountCategories.SiteSupervisor or "SiteEngineer"))
                return BadRequest("Target user must hold a SiteSupervisor or SiteEngineer account category.");

            var inOrg = string.Equals(targetUser.OrganisationId, dbOrgId, StringComparison.Ordinal)
                || await db.Set<BuildZync.Domain.Modules.Organisations.OrganisationMembership>().AsNoTracking().AnyAsync(
                    m => m.OrgId == dbOrgId && m.UserId == dbUserId && m.Status == "Active" && m.RevokedAt == null,
                    cancellationToken);
            if (!inOrg)
                return Forbidden("Target supervisor does not belong to your organisation.");
        }

        var existing = await resolved.Workspace!.ListAssignmentsAsync(
            resolved.OrgId, projectId: null, cancellationToken);
        var forUser = existing.Where(a => a.UserId == request.UserId).ToList();

        var created = StaffAssignmentService.Assign(
            resolved.OrgId,
            request.UserId,
            projectId,
            role,
            resolved.Actor!.UserId,
            DateTimeOffset.UtcNow,
            forUser);

        if (!created.IsSuccess)
            return StaffFailure(created.Error!);

        resolved.Workspace.SaveAssignment(created.Value!);
        return Results.Ok(ToDto(created.Value!));
    }

    private static async Task<IResult> RevokeAssignment(
        Guid projectId,
        Guid assignmentId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var resolved = await ResolvePmProject(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (resolved.Error is not null)
            return resolved.Error;

        var assignment = await resolved.Workspace!.GetAssignmentAsync(assignmentId, cancellationToken);
        if (assignment is null || assignment.ProjectId != projectId ||
            assignment.OrganisationId != resolved.OrgId)
        {
            return Results.NotFound();
        }

        var revoked = StaffAssignmentService.Revoke(assignment, DateTimeOffset.UtcNow);
        if (!revoked.IsSuccess)
            return StaffFailure(revoked.Error!);

        resolved.Workspace.SaveAssignment(revoked.Value!);
        return Results.Ok(ToDto(revoked.Value!));
    }

    private static async Task<IResult> CreateInvite(
        StaffInviteCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may create staff invites.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        if (request is null ||
            string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.Phone) ||
            string.IsNullOrWhiteSpace(request.FullName) ||
            string.IsNullOrWhiteSpace(request.InviteTokenHash))
        {
            return BadRequest("email, phone, fullName and inviteTokenHash are required.");
        }

        if (!Enum.TryParse<StaffAssignedRole>(request.AssignedRole, ignoreCase: true, out var role))
            return BadRequest($"Unknown assignedRole '{request.AssignedRole}'.");

        var workspace = services.GetService<IStaffingWorkspace>();
        if (workspace is null)
            return Unavailable();

        var created = StaffInviteService.Create(
            orgId,
            actorGate.Actor.UserId,
            request.Email,
            request.Phone,
            request.FullName,
            role,
            request.InviteTokenHash,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return StaffFailure(created.Error!);

        workspace.SaveInvitation(created.Value!);
        await Task.CompletedTask;
        return Results.Ok(ToInviteDto(created.Value!));
    }

    private static async Task<IResult> ListInvites(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list staff invites.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var workspace = services.GetService<IStaffingWorkspace>();
        if (workspace is null)
            return Unavailable();

        var invites = await workspace.ListInvitationsAsync(orgId, cancellationToken);
        return Results.Ok(invites.Select(ToInviteDto).ToList());
    }

    private static async Task<IResult> AcceptInvite(
        Guid invitationId,
        StaffInviteAcceptRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (request?.ExpectedInvitationId is Guid expected && expected != invitationId)
            return BadRequest("expectedInvitationId does not match route invitationId.");

        var workspace = services.GetService<IStaffingWorkspace>();
        if (workspace is null)
            return Unavailable();

        var invite = await workspace.GetInvitationAsync(invitationId, cancellationToken);
        if (invite is null)
            return Results.NotFound();

        var db = services.GetService<BuildZyncDbContext>();
        if (db is not null && workspace is not BuildZync.Application.TestSupport.InMemoryStaffingWorkspace)
        {
            var dbUserId = await DbIdCodec.ResolveUserIdAsync(db, actorGate.Actor!.UserId, cancellationToken);
            var acceptingUser = dbUserId is null
                ? null
                : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == dbUserId, cancellationToken);
            if (acceptingUser is null || !string.Equals(acceptingUser.Email, invite.Email, StringComparison.OrdinalIgnoreCase))
                return Forbidden("Authenticated account email does not match this staff invitation.");
        }

        var accepted = StaffInviteService.Accept(invite, actorGate.Actor!.UserId, DateTimeOffset.UtcNow);
        if (!accepted.IsSuccess)
            return StaffFailure(accepted.Error!);

        workspace.SaveInvitation(accepted.Value!);
        return Results.Ok(ToInviteDto(accepted.Value!));
    }

    private static async Task<IResult> RevokeInvite(
        Guid invitationId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may revoke staff invites.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var workspace = services.GetService<IStaffingWorkspace>();
        if (workspace is null)
            return Unavailable();

        var invite = await workspace.GetInvitationAsync(invitationId, cancellationToken);
        if (invite is null || invite.OrganisationId != orgId)
            return Results.NotFound();

        var revoked = StaffInviteService.Revoke(invite, DateTimeOffset.UtcNow);
        if (!revoked.IsSuccess)
            return StaffFailure(revoked.Error!);

        workspace.SaveInvitation(revoked.Value!);
        return Results.Ok(ToInviteDto(revoked.Value!));
    }

    private static async Task<IResult> ExpireInvite(
        Guid invitationId,
        StaffInviteExpireRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may expire staff invites.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var workspace = services.GetService<IStaffingWorkspace>();
        if (workspace is null)
            return Unavailable();

        var invite = await workspace.GetInvitationAsync(invitationId, cancellationToken);
        if (invite is null || invite.OrganisationId != orgId)
            return Results.NotFound();

        var asOf = request?.AsOfUtc ?? DateTimeOffset.UtcNow;
        var expired = StaffInviteService.MarkExpiredIfNeeded(invite, asOf);
        if (!expired.IsSuccess)
            return StaffFailure(expired.Error!);

        workspace.SaveInvitation(expired.Value!);
        return Results.Ok(ToInviteDto(expired.Value!));
    }

    private static async Task<(
        ActorContext? Actor,
        Guid OrgId,
        IStaffingWorkspace? Workspace,
        IResult? Error)> ResolvePmProject(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, Guid.Empty, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return (null, Guid.Empty, null, Forbidden("Only the Contractor PM may manage staff assignments."));

        if (gate.Actor.OrganisationId is not Guid orgId)
            return (null, Guid.Empty, null, Forbidden("PM organisation scope is required."));

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return (null, Guid.Empty, null, Results.NotFound());

        var workspace = services.GetService<IStaffingWorkspace>();
        if (workspace is null)
            return (null, Guid.Empty, null, Unavailable());

        return (gate.Actor, orgId, workspace, null);
    }

    private static StaffAssignmentDto ToDto(StaffAssignment a) =>
        new(
            a.Id,
            a.OrganisationId,
            a.UserId,
            a.ProjectId,
            a.AssignedRole.ToString(),
            a.AssignedByUserId,
            a.IsActive,
            a.AssignedAt,
            a.RevokedAt);

    private static StaffInvitationDto ToInviteDto(StaffInvitation i) =>
        new(
            i.Id,
            i.OrganisationId,
            i.Email,
            i.FullName,
            i.Role.ToString(),
            i.Status.ToString(),
            i.ExpiresAt,
            i.CreatedAt);

    private static IResult StaffFailure(StaffingError error)
    {
        var status = error.Code switch
        {
            StaffingErrorCode.DuplicateActiveAssignment => StatusCodes.Status409Conflict,
            StaffingErrorCode.AssignmentNotActive => StatusCodes.Status409Conflict,
            StaffingErrorCode.InviteRevoked => StatusCodes.Status409Conflict,
            StaffingErrorCode.InviteExpired => StatusCodes.Status409Conflict,
            StaffingErrorCode.RoleNotAllowed => StatusCodes.Status403Forbidden,
            StaffingErrorCode.WrongOrganisation => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Staffing mutation rejected",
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
