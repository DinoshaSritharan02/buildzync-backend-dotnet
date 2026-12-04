using BuildZync.Application.Identity.Onboarding;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace BuildZync.Api.Endpoints.Identity;

/// <summary>
/// Site Supervisor invitation lookup, acceptance, and mandatory first-login password-change endpoints.
/// </summary>
public static class SiteSupervisorAuthEndpoints
{
    public static IEndpointRouteBuilder MapSiteSupervisorAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/v1/auth")
            .WithTags("Supervisor - Auth");

        auth.MapPost("/first-login/change-password", CompleteFirstLoginPasswordChange)
            .AllowAnonymous()
            .WithName("CompleteFirstLoginPasswordChange")
            .WithSummary("Set personal password for an account requiring mandatory first-login password change")
            .Produces<ContractorSignInResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapGet("/supervisor-invitations/{token}", GetStaffInvitationByToken)
            .AllowAnonymous()
            .WithName("LookupStaffInvitationByToken")
            .WithSummary("Look up a site supervisor invitation by single-use activation token")
            .Produces<StaffInvitationDetailsResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/supervisor-invitations/accept", AcceptStaffInvitation)
            .AllowAnonymous()
            .WithName("AcceptStaffInvitation")
            .WithSummary("Accept a site supervisor invitation, set account password, and issue session when gate permits")
            .Produces<ContractorSignInResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    private static async Task<IResult> CompleteFirstLoginPasswordChange(
        HttpContext context,
        FirstLoginChangePasswordRequest? request,
        ContractorRegistrationService service,
        IConfiguration configuration,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Password change payload is required.");
        }

        var result = await service.CompleteFirstLoginPasswordChangeAsync(
            request.UserId,
            request.NewPassword,
            DateTimeOffset.UtcNow,
            cancellationToken);

        if (!result.Success || result.User is null)
        {
            return IdentityAuthEndpointHelpers.MapOperationFailure(result);
        }

        return await IdentityAuthEndpointHelpers.IssueActivatedOrFailOpenSignInAsync(
            context,
            result.User,
            result.Organisation,
            request.ClientPlatform ?? "AngularContractor",
            "FirstLoginPasswordChange",
            configuration,
            services,
            failClosedOnDisabledGate: false,
            activated: true,
            cancellationToken);
    }

    private static async Task<IResult> GetStaffInvitationByToken(
        HttpContext context,
        string token,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var lookup = await service.LookupStaffInvitationAsync(token, DateTimeOffset.UtcNow, cancellationToken);
        if (lookup is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status404NotFound, "Invitation not found", "Invitation token is invalid or unavailable.");
        }

        var inv = lookup.Invitation;
        var mappedStatus = inv.Status switch
        {
            "Accepted" => "Accepted",
            "Revoked" => "Revoked",
            "Expired" => "Expired",
            _ => "PendingInvite"
        };

        return Results.Ok(new StaffInvitationDetailsResponse(
            Id: inv.Id,
            OrgId: inv.OrgId,
            OrgName: lookup.Organisation.LegalName,
            InviteeName: inv.FullName,
            InviteeEmail: inv.Email,
            InviteePhone: inv.Phone,
            Role: inv.Role,
            AssignedProjectIds: lookup.AssignedProjectIds,
            PackageScope: "Site Execution",
            CanAttestReceipt: string.Equals(inv.Role, AccountCategories.SiteSupervisor, StringComparison.OrdinalIgnoreCase),
            Status: mappedStatus,
            InvitedByPmName: lookup.InvitedByUser?.FullName ?? "Contracting Firm PM",
            InvitedAt: inv.CreatedAt,
            ExpiresAt: inv.ExpiresAt,
            Token: token));
    }

    private static async Task<IResult> AcceptStaffInvitation(
        HttpContext context,
        AcceptStaffInvitationRequest? request,
        ContractorRegistrationService service,
        IConfiguration configuration,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Invitation acceptance payload is required.");
        }

        var result = await service.AcceptStaffInvitationAsync(
            request.Token,
            request.FullName,
            request.Phone,
            request.Password,
            DateTimeOffset.UtcNow,
            cancellationToken);

        if (!result.Success || result.User is null)
        {
            if (result.Rejection == ContractorRegistrationRejection.DuplicateEmail)
            {
                return SessionEndpoints.Problem(
                    StatusCodes.Status409Conflict,
                    "Invitation conflict",
                    result.ErrorMessage ?? "Account or invitation conflict.");
            }

            return IdentityAuthEndpointHelpers.MapOperationFailure(result);
        }

        return await IdentityAuthEndpointHelpers.IssueActivatedOrFailOpenSignInAsync(
            context,
            result.User,
            result.Organisation,
            request.ClientPlatform ?? "AngularContractor",
            "StaffInvitationAccept",
            configuration,
            services,
            failClosedOnDisabledGate: false,
            activated: true,
            cancellationToken);
    }
}
