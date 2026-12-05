using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Api.Endpoints.Identity;

/// <summary>
/// Project Owner registration, OTP verification resend, and mobile Owner session issuance endpoints.
/// </summary>
public static class ProjectOwnerAuthEndpoints
{
    public static IEndpointRouteBuilder MapProjectOwnerAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/v1/auth")
            .WithTags("Owner - Auth");

        auth.MapPost("/owner/register", RegisterOwner)
            .AllowAnonymous()
            .WithName("RegisterOwnerAccount")
            .WithSummary("Register a Project Owner account with 6-digit email OTP verification")
            .Produces<ContractorRegisterResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/owner/resend-otp", IdentityAuthEndpointHelpers.ResendRegistrationOtp)
            .AllowAnonymous()
            .WithName("ResendOwnerRegistrationOtp")
            .WithSummary("Re-issue a 6-digit verification OTP for a pending Project Owner registration")
            .Produces<ContractorResendOtpResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    private static async Task<IResult> RegisterOwner(
        HttpContext context,
        OwnerRegisterRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Owner registration payload is required.");
        }

        var result = await service.RegisterOwnerAsync(
            new OwnerRegisterCommand(
                request.FullName,
                request.Email,
                request.Password,
                request.Phone,
                request.District,
                request.PreferredLanguage,
                DateTimeOffset.UtcNow),
            cancellationToken);

        if (!result.Success)
        {
            var status = result.Rejection == ContractorRegistrationRejection.DuplicateEmail
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status400BadRequest;

            return SessionEndpoints.Problem(
                status,
                "Owner registration rejected",
                result.ErrorMessage ?? "Registration failed.");
        }

        return Results.Created(
            $"/v1/auth/owner/{result.User!.Id}",
            new ContractorRegisterResponse(
                Ok: true,
                RequiresOtp: true,
                Email: result.User.Email,
                UserId: result.User.Id,
                OrganisationId: null,
                VerificationRequired: true));
    }

    internal static async Task<IResult?> TryIssueMobileOwnerSessionAsync(
        User user,
        string clientPlatform,
        string clientLabel,
        IServiceProvider services,
        bool failClosedOnDisabledGate,
        CancellationToken cancellationToken,
        bool replaceOldestSession = false)
    {
        var gate = services.GetService<ISessionIssuanceGate>() ?? new ProductionSessionIssuanceGate();
        var sessionSvc = services.GetService<ITrustedSessionCreationService>();
        var issuer = services.GetService<BuildZyncAccessTokenIssuer>();
        if (!gate.IsIssuanceApproved || sessionSvc is null || issuer is null)
        {
            return failClosedOnDisabledGate
                ? SessionEndpoints.Problem(
                    StatusCodes.Status503ServiceUnavailable,
                    "Session issuance unavailable",
                    "Session issuance is not enabled on this host.")
                : null;
        }

        var created = await sessionSvc.CreateSessionAsync(
            new TrustedSessionCreationCommand(
                user.Id,
                clientPlatform,
                DateTimeOffset.UtcNow,
                ServerVerifiedMfaAt: null,
                ClientLabel: clientLabel,
                ReplaceOldestSession: replaceOldestSession),
            cancellationToken);

        if (!created.Success || string.IsNullOrWhiteSpace(created.AccessToken))
        {
            if (created.Rejection == SessionCreationRejection.ActiveFamilyLimitReached)
            {
                return SessionEndpoints.ProblemWithCode(
                    StatusCodes.Status409Conflict,
                    "Active session limit reached",
                    created.Reason ?? "Session family could not be admitted. Active family limit reached.",
                    "SESSION_ACTIVE_FAMILY_LIMIT_REACHED");
            }

            return SessionEndpoints.Problem(
                StatusCodes.Status503ServiceUnavailable,
                "Session issuance failed",
                created.Reason ?? "Unable to establish authenticated session.");
        }

        return Results.Ok(new MobileOwnerSessionResponse(
            UserId: user.Id,
            Email: user.Email,
            FullName: user.FullName,
            PhoneNumber: user.Phone,
            District: user.Address,
            PreferredLanguage: user.PreferredLocale,
            AccessToken: created.AccessToken,
            RefreshToken: created.RawRefreshToken ?? string.Empty,
            ExpiresAt: created.IdleExpiresAt ?? DateTimeOffset.UtcNow.AddMinutes(15),
            UserCategory: "OWNER"));
    }
}
