using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.FieldOperations;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-10/14 workforce registry, day allocation, machinery hire + PM labour-cost ledger.
/// </summary>
public static class ActiveProjectWorkforceEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectWorkforceEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/contractor/workforce", ListWorkforce)
            .WithName("ListContractorWorkforce")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("List organisation workforce members (records only — no login).");

        app.MapGet(
                "/v1/contractor/workforce/{memberId:guid}",
                GetWorkforceMember)
            .WithName("GetContractorWorkforceMember")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Get one workforce member (no wage leak on this projection).");

        app.MapPost("/v1/contractor/workforce", RegisterWorkforce)
            .WithName("RegisterContractorWorkforce")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM registers a workforce member record (no BuildZync account).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/workforce-allocations",
                AllocateWorkforce)
            .WithName("AllocateWorkforceDay")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Supervisor/PM allocates a workforce member to a project day (no login).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/workforce-allocations",
                ListAllocations)
            .WithName("ListWorkforceAllocations")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM/Supervisor lists day allocations for a project (optional date filter).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/machinery-rentals",
                RegisterMachinery)
            .WithName("RegisterMachineryRental")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM registers active-on-site plant hire for the day ledger.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/machinery-rentals",
                ListMachinery)
            .WithName("ListMachineryRentals")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM lists machinery hire rows for the project (firm-private rates).");

        // Register v2.3 synonym paths (same handlers as machinery-rentals).
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/machinery",
                RegisterMachinery)
            .WithName("RegisterMachinery")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM books plant hire (register synonym of machinery-rentals).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/machinery",
                ListMachinery)
            .WithName("ListMachinery")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM lists plant hire (register synonym of machinery-rentals).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/machinery-rentals/{rentalId:guid}",
                GetMachinery)
            .WithName("GetMachineryRental")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM loads one machinery hire row (firm-private rates).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/machinery-rentals/{rentalId:guid}/demobilise",
                DemobiliseMachinery)
            .WithName("DemobiliseMachineryRental")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM demobilises plant hire so same-day ledger excludes hire accrual.");

        app.MapPut(
                "/v1/contractor/workforce/{memberId:guid}/labour-rate",
                UpsertLabourRate)
            .WithName("UpsertWorkforceLabourRate")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM upserts a private daily wage (never Owner-projected).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/labour-cost-summary",
                GetLabourCostSummary)
            .WithName("GetLabourCostSummary")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM day labour/machinery ledger with private wages (redacted from Owner).");

        return app;
    }

    private static async Task<IResult> ListWorkforce(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list organisation workforce.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        // Explicit denial of worker login provisioning.
        _ = WorkforceLedgerService.RejectWorkerAccountProvisioning();

        var members = await workspace.ListWorkforceAsync(orgId, cancellationToken);
        var payload = members.Select(m => new WorkforceMemberDto(
            m.Id, m.OrganisationId, m.FullName, m.TradeType, m.IsActive)).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> GetWorkforceMember(
        Guid memberId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may load organisation workforce.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var member = await workspace.GetWorkforceMemberAsync(memberId, cancellationToken);
        if (member is null || member.OrganisationId != orgId)
            return Results.NotFound();

        // Wage/rate never appear on this member projection.
        return Results.Ok(new WorkforceMemberDto(
            member.Id, member.OrganisationId, member.FullName, member.TradeType, member.IsActive));
    }

    private static async Task<IResult> RegisterWorkforce(
        WorkforceRegisterRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may register workforce members.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        if (request is null || string.IsNullOrWhiteSpace(request.FullName) ||
            string.IsNullOrWhiteSpace(request.TradeType))
        {
            return BadRequest("fullName and tradeType are required.");
        }

        var denied = WorkforceLedgerService.RejectWorkerAccountProvisioning();
        if (!denied.IsSuccess)
        {
            // Expected constant denial — workers stay records only.
        }

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var member = new WorkforceMember(
            Guid.NewGuid(),
            orgId,
            request.FullName.Trim(),
            request.TradeType.Trim(),
            IsActive: true);

        workspace.SaveWorkforceMember(member);

        if (request.DailyWageMinorUnits is long wage)
        {
            var rate = WorkforceLedgerService.UpsertLabourRate(orgId, member.Id, wage);
            if (!rate.IsSuccess)
                return LedgerFailure(rate.Error!);

            workspace.SaveLabourRate(rate.Value!);
        }

        await Task.CompletedTask;
        return Results.Ok(new WorkforceMemberDto(
            member.Id, member.OrganisationId, member.FullName, member.TradeType, member.IsActive));
    }

    private static async Task<IResult> AllocateWorkforce(
        Guid projectId,
        WorkforceAllocateRequest? request,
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
            return Forbidden("Only the Contractor PM or Site Supervisor may allocate workforce.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("Organisation scope is required.");

        if (request is null || request.WorkforceMemberId == Guid.Empty)
            return BadRequest("workforceMemberId is required.");

        if (!Enum.TryParse<ShiftType>(request.ShiftType, ignoreCase: true, out var shift))
            return BadRequest($"Unknown shiftType '{request.ShiftType}'.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var member = await workspace.GetWorkforceMemberAsync(request.WorkforceMemberId, cancellationToken);
        if (member is null || member.OrganisationId != orgId || !member.IsActive)
            return Results.NotFound();

        var allocated = WorkforceLedgerService.Allocate(
            projectId,
            request.WorkforceMemberId,
            request.DutyDate,
            shift,
            gate.Actor.UserId,
            request.TaskId);

        if (!allocated.IsSuccess)
            return LedgerFailure(allocated.Error!);

        workspace.SaveAllocation(allocated.Value!);
        return Results.Ok(ToAllocationDto(allocated.Value!));
    }

    private static async Task<IResult> ListAllocations(
        Guid projectId,
        DateOnly? date,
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
            return Forbidden("Only the Contractor PM or Site Supervisor may list workforce allocations.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var rows = await workspace.ListAllocationsAsync(projectId, date, cancellationToken);
        return Results.Ok(rows.Select(ToAllocationDto).ToList());
    }

    private static async Task<IResult> RegisterMachinery(
        Guid projectId,
        MachineryRentalRegisterRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may register machinery rentals.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        if (request is null ||
            string.IsNullOrWhiteSpace(request.EquipmentType) ||
            request.SupplierVendorId == Guid.Empty)
        {
            return BadRequest("equipmentType and supplierVendorId are required.");
        }

        if (request.DailyRateMinorUnits < 0)
            return BadRequest("dailyRateMinorUnits cannot be negative.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var rental = new MachineryRental(
            Guid.NewGuid(),
            projectId,
            orgId,
            request.EquipmentType.Trim(),
            request.SupplierVendorId,
            request.StartDate,
            request.EndDate,
            request.DailyRateMinorUnits,
            request.OperatorIncluded,
            MachineryRentalStatus.ActiveOnSite);

        workspace.SaveMachinery(rental);
        await Task.CompletedTask;
        return Results.Ok(ToMachineryDto(rental));
    }

    private static async Task<IResult> ListMachinery(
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

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list machinery rentals.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var rentals = await workspace.ListMachineryAsync(projectId, orgId, cancellationToken);
        return Results.Ok(rentals.Select(ToMachineryDto).ToList());
    }

    private static async Task<IResult> GetMachinery(
        Guid projectId,
        Guid rentalId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may load machinery rentals.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var rentals = await workspace.ListMachineryAsync(projectId, orgId, cancellationToken);
        var rental = rentals.FirstOrDefault(r => r.Id == rentalId);
        return rental is null ? Results.NotFound() : Results.Ok(ToMachineryDto(rental));
    }

    private static async Task<IResult> DemobiliseMachinery(
        Guid projectId,
        Guid rentalId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may demobilise machinery rentals.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var rentals = await workspace.ListMachineryAsync(projectId, orgId, cancellationToken);
        var rental = rentals.FirstOrDefault(r => r.Id == rentalId);
        if (rental is null)
            return Results.NotFound();

        if (rental.Status == MachineryRentalStatus.Demobilised)
            return Results.Ok(ToMachineryDto(rental));

        var demobilised = rental with
        {
            Status = MachineryRentalStatus.Demobilised,
            EndDate = rental.EndDate ?? DateOnly.FromDateTime(DateTime.UtcNow)
        };
        workspace.SaveMachinery(demobilised);
        await Task.CompletedTask;
        return Results.Ok(ToMachineryDto(demobilised));
    }

    private static async Task<IResult> UpsertLabourRate(
        Guid memberId,
        LabourRateUpsertRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var actorGate = await SyntheticActorEndpointGate.ResolveActorAsync(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate.Error;

        if (actorGate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may upsert labour rates.");

        if (actorGate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        if (request is null)
            return BadRequest("Request body is required.");

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var member = await workspace.GetWorkforceMemberAsync(memberId, cancellationToken);
        if (member is null || member.OrganisationId != orgId)
            return Results.NotFound();

        var rate = WorkforceLedgerService.UpsertLabourRate(orgId, memberId, request.DailyWageMinorUnits);
        if (!rate.IsSuccess)
            return LedgerFailure(rate.Error!);

        workspace.SaveLabourRate(rate.Value!);
        await Task.CompletedTask;
        return Results.Ok(new LabourRateDto(
            rate.Value!.WorkforceMemberId,
            rate.Value.OrganisationId,
            rate.Value.DailyWageMinorUnits));
    }

    private static async Task<IResult> GetLabourCostSummary(
        Guid projectId,
        DateOnly? date,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        RoleScopedLedgerProjectionPolicy ledgerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may view labour-cost summaries.");

        if (gate.Actor.OrganisationId is not Guid orgId)
            return Forbidden("PM organisation scope is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IAttendanceWorkspace>();
        if (workspace is null)
            return Unavailable();

        var ledgerDate = date ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var members = await workspace.ListWorkforceAsync(orgId, cancellationToken);
        var attendance = await workspace.ListAttendanceAsync(
            projectId, ledgerDate, gate.Actor, cancellationToken);
        var rates = await workspace.ListLabourRatesAsync(orgId, cancellationToken);
        var machinery = await workspace.ListMachineryAsync(projectId, orgId, cancellationToken);

        var built = WorkforceLedgerService.BuildDayLedger(
            projectId,
            orgId,
            ledgerDate,
            members,
            attendance,
            rates,
            machinery);

        if (!built.IsSuccess)
            return LedgerFailure(built.Error!);

        var dto = ledgerPolicy.ProjectForPm(gate.Actor, built.Value!);
        return Results.Ok(dto);
    }

    private static WorkforceAllocationDto ToAllocationDto(WorkforceDailyAllocation a) =>
        new(
            a.Id,
            a.ProjectId,
            a.WorkforceMemberId,
            a.TaskId,
            a.DutyDate,
            a.ShiftType.ToString(),
            a.AllocatedBySupervisorId,
            a.CreatedAt);

    private static MachineryRentalDto ToMachineryDto(MachineryRental r) =>
        new(
            r.Id,
            r.ProjectId,
            r.OrganisationId,
            r.EquipmentType,
            r.SupplierVendorId,
            r.StartDate,
            r.EndDate,
            r.DailyRateMinorUnits,
            r.OperatorIncluded,
            r.Status.ToString());

    private static IResult LedgerFailure(LedgerError error)
    {
        var status = error.Code switch
        {
            LedgerErrorCode.WorkerAccountDenied => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Workforce ledger rejected",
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
