using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Api.Endpoints.Identity;

/// <summary>
/// Platform Admin authentication and mandatory server-side MFA challenge endpoints.
/// </summary>
public static class AdminAuthEndpoints
{
    public static IEndpointRouteBuilder MapAdminAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var adminAuth = endpoints.MapGroup("/v1/auth/admin")
            .WithTags("Admin - Auth");

        adminAuth.MapPost("/sign-in", SignInAdmin)
            .AllowAnonymous()
            .WithName("SignInPlatformAdmin")
            .WithSummary("Authenticate Platform Admin credentials and initiate mandatory server-side MFA challenge")
            .Produces<AdminMfaChallengeResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .RequireCors("BuildZyncSessionBrowser");

        adminAuth.MapPost("/mfa/verify", VerifyAdminMfa)
            .AllowAnonymous()
            .WithName("VerifyPlatformAdminMfa")
            .WithSummary("Verify Platform Admin MFA challenge and establish an Admin browser session (or resend challenge when action=\"resend\", returning AdminMfaChallengeResponse)")
            .Produces<AdminSessionContextResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    private static async Task<IResult> SignInAdmin(
        HttpContext context,
        ContractorSignInRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Sign-in payload is required.");
        }

        if (request.ClientClaimsMfaVerified || request.MfaVerified)
        {
            return SessionEndpoints.Problem(
                StatusCodes.Status403Forbidden,
                "MFA bypass rejected",
                "Client-asserted MFA flags cannot bypass server-side verification.");
        }

        if (!await service.IsPlatformAdminEmailAsync(request.Email, cancellationToken))
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication rejected", "Invalid Platform Admin credentials.");
        }

        return await StartMfaChallengeAsync(request, service, cancellationToken);
    }

    private static async Task<IResult> VerifyAdminMfa(
        HttpContext context,
        ContractorVerifyOtpRequest? request,
        ContractorRegistrationService service,
        IConfiguration configuration,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null || string.IsNullOrWhiteSpace(request.ChallengeId))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Admin MFA challengeId is required.");
        }

        if (request.ClientClaimsVerified)
        {
            return SessionEndpoints.Problem(
                StatusCodes.Status403Forbidden,
                "MFA bypass rejected",
                "Client-asserted verification flags cannot bypass server-side verification.");
        }

        return await HandleMfaChallengeAsync(
            context,
            request,
            service,
            configuration,
            services,
            cancellationToken);
    }

    internal static async Task<IResult> StartMfaChallengeAsync(
        ContractorSignInRequest request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        var adminResult = await service.StartAdminSignInMfaAsync(request.Email, request.Password, DateTimeOffset.UtcNow, cancellationToken);
        if (!adminResult.Success || adminResult.User is null || adminResult.Challenge is null)
        {
            return IdentityAuthEndpointHelpers.MapRejectionStatus(adminResult.Rejection, adminResult.ErrorMessage ?? "Authentication rejected.");
        }

        return Results.Ok(new AdminMfaChallengeResponse(
            ChallengeId: adminResult.Challenge.Id,
            ExpiresAtUtc: adminResult.Challenge.ExpiresAt,
            MaskedEmail: ContractorRegistrationService.MaskEmailAddress(adminResult.User.Email),
            ResendAvailableAtUtc: DateTimeOffset.UtcNow.AddSeconds(30)));
    }

    internal static async Task<IResult> HandleMfaChallengeAsync(
        HttpContext context,
        ContractorVerifyOtpRequest request,
        ContractorRegistrationService service,
        IConfiguration configuration,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (string.Equals(request.Action, "resend", StringComparison.OrdinalIgnoreCase))
        {
            var resent = await service.ResendAdminMfaAsync(request.ChallengeId!, DateTimeOffset.UtcNow, cancellationToken);
            if (!resent.Success || resent.User is null || resent.Challenge is null)
            {
                return IdentityAuthEndpointHelpers.MapRejectionStatus(resent.Rejection, resent.ErrorMessage ?? "Unable to resend MFA challenge.");
            }

            return Results.Ok(new AdminMfaChallengeResponse(
                ChallengeId: resent.Challenge.Id,
                ExpiresAtUtc: resent.Challenge.ExpiresAt,
                MaskedEmail: ContractorRegistrationService.MaskEmailAddress(resent.User.Email),
                ResendAvailableAtUtc: DateTimeOffset.UtcNow.AddSeconds(30)));
        }

        var mfaResult = await service.VerifyAdminMfaAsync(
            request.ChallengeId!,
            request.Code ?? string.Empty,
            DateTimeOffset.UtcNow,
            cancellationToken);
        if (!mfaResult.Success || mfaResult.User is null)
        {
            return IdentityAuthEndpointHelpers.MapOperationFailure(mfaResult);
        }

        var gate = services.GetService<ISessionIssuanceGate>() ?? new ProductionSessionIssuanceGate();
        var sessionSvc = services.GetService<ITrustedSessionCreationService>();
        var issuer = services.GetService<BuildZyncAccessTokenIssuer>();
        if (!gate.IsIssuanceApproved || sessionSvc is null || issuer is null)
        {
            return SessionEndpoints.Problem(
                StatusCodes.Status503ServiceUnavailable,
                "Session issuance unavailable",
                "Session issuance is not enabled on this host.");
        }

        var now = DateTimeOffset.UtcNow;
        var created = await sessionSvc.CreateSessionAsync(
            new TrustedSessionCreationCommand(
                mfaResult.User.Id,
                "AngularAdmin",
                now,
                ServerVerifiedMfaAt: now,
                ClientLabel: "PlatformAdminMfa",
                ReplaceOldestSession: request.ReplaceOldestSession),
            cancellationToken);

        if (!created.Success || string.IsNullOrWhiteSpace(created.AccessToken))
        {
            if (created.Rejection == SessionCreationRejection.ActiveFamilyLimitReached)
            {
                await service.ReleaseAdminMfaChallengeForSessionLimitAsync(request.ChallengeId!, cancellationToken);
                return SessionEndpoints.ProblemWithCode(
                    StatusCodes.Status409Conflict,
                    "Active session limit reached",
                    created.Reason ?? "Session family could not be admitted. Active family limit reached.",
                    "SESSION_ACTIVE_FAMILY_LIMIT_REACHED");
            }

            return SessionEndpoints.Problem(
                StatusCodes.Status503ServiceUnavailable,
                "Session issuance failed",
                created.Reason ?? "Unable to establish Admin session.");
        }

        IdentityAuthEndpointHelpers.AppendBrowserCookies(context, configuration, created.RawRefreshToken!, isAdminSession: true);
        return Results.Ok(new AdminSessionContextResponse(
            UserId: mfaResult.User.Id,
            Email: mfaResult.User.Email,
            FullName: mfaResult.User.FullName,
            Role: AccountCategories.PlatformAdmin,
            MfaVerified: true,
            TokenVersion: mfaResult.User.TokenVersion,
            ExpiresAtUtc: created.IdleExpiresAt ?? now.AddMinutes(5),
            AccountState: mfaResult.User.AccountState,
            AccessToken: created.AccessToken));
    }
}
