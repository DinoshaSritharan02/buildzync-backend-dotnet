using System.Security.Claims;
using System.Security.Cryptography;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Api.Endpoints.Identity;

public sealed record UpdateMyProfileRequest(
    string? Name = null,
    string? FullName = null,
    string? Phone = null,
    string? District = null,
    string? PreferredLocale = null,
    string? AvatarAssetId = null,
    string? AvatarUrl = null);

public sealed record ChangeMyPasswordRequest(
    string? CurrentPassword,
    string NewPassword);

public sealed record DeleteMyAccountRequest(
    string? CurrentPassword = null,
    string? ConfirmationText = null);

public sealed record DeactivateMyAccountRequest(
    string? CurrentPassword = null,
    string? ConfirmationText = null);

/// <summary>
/// Shared identity profile, recovery, unified sign-in/OTP verification dispatchers,
/// and session/cookie helpers used across all role-specific auth endpoint modules.
/// </summary>
internal static class IdentityAuthEndpointHelpers
{
    internal static IEndpointRouteBuilder MapSharedIdentityAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/v1/auth")
            .WithTags("Shared - Auth & Profile");

        auth.MapGet("/me", GetCurrentUser)
            .RequireAuthorization()
            .WithName("GetCurrentAuthenticatedUser")
            .WithSummary("Resolve the canonical BuildZync user profile for the active authenticated session")
            .Produces<ContractorAuthUserDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapGet("/v1/me", GetCurrentUser)
            .RequireAuthorization()
            .WithTags("Shared - Auth & Profile")
            .WithName("GetCanonicalMeProfile")
            .WithSummary("Resolve canonical user profile for Flutter Owner and web portals")
            .Produces<ContractorAuthUserDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPatch("/v1/me", UpdateCurrentUserProfile)
            .RequireAuthorization()
            .WithTags("Shared - Auth & Profile")
            .WithName("UpdateCanonicalMeProfile")
            .WithSummary("Update current user profile fields (name, phone, district, preferredLocale)")
            .Produces<ContractorAuthUserDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapGet("/v1/me/linked-identities", GetMyLinkedIdentities)
            .RequireAuthorization()
            .WithTags("Shared - Auth & Profile")
            .WithName("ListMyLinkedIdentities")
            .WithSummary("List safely redacted external identity links for the current authenticated user")
            .Produces<IReadOnlyList<LinkedExternalIdentityDto>>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapDelete("/v1/me/linked-identities/{identityId}", DeleteMyLinkedIdentity)
            .RequireAuthorization()
            .WithTags("Shared - Auth & Profile")
            .WithName("RemoveMyLinkedIdentity")
            .WithSummary("Unlink an external identity while enforcing at least one remaining authentication factor")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/me/change-password", ChangeMyPassword)
            .RequireAuthorization()
            .WithTags("Shared - Auth & Profile")
            .WithName("ChangeMyPassword")
            .WithSummary("Change password for the authenticated user and revoke other active sessions")
            .Produces(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/me/delete-account", DeleteMyAccount)
            .RequireAuthorization()
            .WithTags("Shared - Auth & Profile")
            .WithName("DeleteMyAccount")
            .WithSummary("Permanently deactivate and anonymize the authenticated account if no active projects are in progress")
            .Produces(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/me/deactivate-account", DeactivateMyAccount)
            .RequireAuthorization()
            .WithTags("Shared - Auth & Profile")
            .WithName("DeactivateMyAccount")
            .WithSummary("Deactivate the authenticated account when no active projects are in progress")
            .Produces(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/mfa/verify", VerifyOtpOrAdminMfa)
            .AllowAnonymous()
            .WithName("VerifyOtpOrAdminMfa")
            .WithSummary("Verify 6-digit registration OTP or Admin MFA challenge and issue session when gate permits (Admin challenges return AdminSessionContextResponse or AdminMfaChallengeResponse)")
            .Produces<ContractorSignInResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/sign-in", SignInAccount)
            .AllowAnonymous()
            .WithName("SignInAccount")
            .WithSummary("Authenticate Owner, Contractor, Supervisor, or Admin credentials (returns ContractorSignInResponse, AdminMfaChallengeResponse for Admins, or MobileOwnerSessionResponse for Flutter Owner)")
            .Produces<ContractorSignInResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/recovery/start", StartPasswordRecovery)
            .AllowAnonymous()
            .WithName("StartPasswordRecovery")
            .WithSummary("Request a 6-digit password recovery verification code via email")
            .Produces<PasswordRecoveryStartResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/recovery/verify", VerifyPasswordRecovery)
            .AllowAnonymous()
            .WithName("VerifyPasswordRecovery")
            .WithSummary("Validate the 6-digit recovery code before the client unlocks new-password fields")
            .Produces<PasswordRecoveryVerifyResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/recovery/complete", CompletePasswordRecovery)
            .AllowAnonymous()
            .WithName("CompletePasswordRecovery")
            .WithSummary("Re-verify recovery code, reject reused current password, update password, and revoke sessions")
            .Produces<PasswordRecoveryCompleteResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    internal static async Task<string?> ResolveValidatedUserIdAsync(
        HttpContext context,
        IActiveSessionStateResolver stateResolver,
        CancellationToken cancellationToken)
    {
        var userId = context.User.FindFirstValue("sub") ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var familyId = context.User.FindFirstValue("sid");
        if (context.User.Identity?.IsAuthenticated != true
            || string.IsNullOrWhiteSpace(userId)
            || string.IsNullOrWhiteSpace(familyId))
        {
            return null;
        }

        var activeState = await stateResolver.ResolveAsync(userId, familyId, cancellationToken);
        return activeState is null ? null : userId;
    }

    private static async Task<IResult> GetCurrentUser(
        HttpContext context,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var summary = await service.FindCurrentUserSummaryAsync(userId, cancellationToken);
        if (summary is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Account unavailable", "Canonical account could not be resolved.");
        }

        var avatarUrl = await IdentityAuthEndpointHelpers.ResolveAvatarDisplayUrlAsync(
            summary.Value.User.AvatarUrl, context, cancellationToken);
        return Results.Ok(MapAuthUserDto(summary.Value.User, summary.Value.Organisation, summary.Value.ProjectIds, avatarUrl));
    }

    private static async Task<IResult> UpdateCurrentUserProfile(
        HttpContext context,
        UpdateMyProfileRequest? request,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var resolvedAvatarUrl = request?.AvatarUrl;
        if (!string.IsNullOrWhiteSpace(request?.AvatarAssetId))
        {
            resolvedAvatarUrl = $"/v1/files/{request.AvatarAssetId.Trim()}/download-url";
        }

        var name = request?.Name ?? request?.FullName ?? string.Empty;
        var updated = await service.UpdateCurrentUserProfileAsync(
            userId,
            name,
            request?.Phone,
            request?.District,
            request?.PreferredLocale,
            resolvedAvatarUrl,
            cancellationToken);

        if (updated is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Account unavailable", "Canonical account could not be resolved.");
        }

        var displayAvatarUrl = await ResolveAvatarDisplayUrlAsync(updated.Value.User.AvatarUrl, context, cancellationToken);
        return Results.Ok(MapAuthUserDto(updated.Value.User, updated.Value.Organisation, updated.Value.ProjectIds, displayAvatarUrl));
    }

    private static async Task<IResult> GetMyLinkedIdentities(
        HttpContext context,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var links = await service.GetLinkedIdentitiesAsync(userId, cancellationToken);
        var payload = links
            .Select(l => new LinkedExternalIdentityDto(
                l.Id,
                l.ProviderCode,
                l.EmailAtLink,
                l.LinkMethod,
                l.LinkStatus,
                l.LinkedAt,
                l.LastAuthenticatedAt))
            .ToArray();

        return Results.Ok(payload);
    }

    private static async Task<IResult> DeleteMyLinkedIdentity(
        HttpContext context,
        string identityId,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var result = await service.RemoveLinkedIdentityAsync(userId, identityId, DateTimeOffset.UtcNow, cancellationToken);
        if (!result.Success)
        {
            return MapOperationFailure(result);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> ChangeMyPassword(
        HttpContext context,
        ChangeMyPasswordRequest? request,
        IActiveSessionStateResolver stateResolver,
        AccountLifecycleService lifecycleService,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.NewPassword))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "New password is required.");
        }

        var currentFamilyId = context.User.FindFirstValue("sid");
        var result = await lifecycleService.ChangePasswordAsync(
            userId,
            request.CurrentPassword,
            request.NewPassword,
            currentFamilyId,
            DateTimeOffset.UtcNow,
            cancellationToken);

        return result.Success
            ? Results.Ok(new { ok = true, message = "Password updated successfully." })
            : MapLifecycleFailure(result);
    }

    private static async Task<IResult> DeleteMyAccount(
        HttpContext context,
        DeleteMyAccountRequest? request,
        IConfiguration configuration,
        IActiveSessionStateResolver stateResolver,
        AccountLifecycleService lifecycleService,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var result = await lifecycleService.DeleteAccountAsync(
            userId,
            request?.CurrentPassword,
            request?.ConfirmationText,
            isSystemAutoDelete: false,
            DateTimeOffset.UtcNow,
            cancellationToken);

        if (!result.Success)
        {
            return MapLifecycleFailure(result);
        }

        SessionEndpoints.ClearRefreshCookies(context.Response, SessionEndpoints.CreateRefreshCookieOptions(configuration));
        return Results.Ok(new { ok = true, deleted = true });
    }

    private static async Task<IResult> DeactivateMyAccount(
        HttpContext context,
        DeactivateMyAccountRequest? request,
        IConfiguration configuration,
        IActiveSessionStateResolver stateResolver,
        AccountLifecycleService lifecycleService,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var result = await lifecycleService.DeactivateAccountAsync(
            userId,
            request?.CurrentPassword,
            request?.ConfirmationText,
            DateTimeOffset.UtcNow,
            cancellationToken);

        if (!result.Success)
        {
            return MapLifecycleFailure(result);
        }

        SessionEndpoints.ClearRefreshCookies(context.Response, SessionEndpoints.CreateRefreshCookieOptions(configuration));
        return Results.Ok(new { ok = true, deactivated = true });
    }

    private static IResult MapLifecycleFailure(AccountLifecycleResult result)
    {
        var status = result.Failure switch
        {
            AccountLifecycleFailure.Unauthorized => StatusCodes.Status401Unauthorized,
            AccountLifecycleFailure.Forbidden => StatusCodes.Status403Forbidden,
            AccountLifecycleFailure.NotFound => StatusCodes.Status404NotFound,
            AccountLifecycleFailure.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        var title = status switch
        {
            StatusCodes.Status401Unauthorized => "Authentication required",
            StatusCodes.Status403Forbidden => "Action forbidden",
            StatusCodes.Status404NotFound => "Account not found",
            StatusCodes.Status409Conflict => "Action blocked",
            _ => "Invalid request"
        };
        return SessionEndpoints.Problem(status, title, result.ErrorMessage ?? "Request rejected.");
    }

    internal static async Task<IResult> ResendRegistrationOtp(
        HttpContext context,
        ContractorResendOtpRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null || string.IsNullOrWhiteSpace(request.Email))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Work email is required.");
        }

        var accepted = await service.ResendOtpAsync(request.Email, DateTimeOffset.UtcNow, cancellationToken);
        if (!accepted)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid email", "Enter a valid work email address.");
        }

        return Results.Ok(new ContractorResendOtpResponse(true, request.Email.Trim().ToLowerInvariant()));
    }

    private static async Task<IResult> VerifyOtpOrAdminMfa(
        HttpContext context,
        ContractorVerifyOtpRequest? request,
        ContractorRegistrationService service,
        IConfiguration configuration,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Verification payload is required.");
        }

        if (request.ClientClaimsVerified)
        {
            return SessionEndpoints.Problem(
                StatusCodes.Status403Forbidden,
                "MFA bypass rejected",
                "Client-asserted verification flags cannot bypass server-side verification.");
        }

        // Branch 1: Platform Admin MFA resend or challenge verification
        if (!string.IsNullOrWhiteSpace(request.ChallengeId))
        {
            return await AdminAuthEndpoints.HandleMfaChallengeAsync(
                context,
                request,
                service,
                configuration,
                services,
                cancellationToken);
        }

        // Branch 2: Contractor or Project Owner Email OTP Verification
        var result = await service.VerifyOtpAsync(
            request.Email ?? string.Empty,
            request.Code ?? string.Empty,
            DateTimeOffset.UtcNow,
            cancellationToken);
        if (!result.Success || result.User is null)
        {
            return MapOperationFailure(result);
        }

        if (string.Equals(result.User.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal)
            && !string.Equals(request.ClientPlatform, "AngularContractor", StringComparison.Ordinal))
        {
            var mobileResult = await ProjectOwnerAuthEndpoints.TryIssueMobileOwnerSessionAsync(
                result.User,
                request.ClientPlatform ?? "FlutterOwner",
                "OwnerRegistrationOtp",
                services,
                failClosedOnDisabledGate: false,
                cancellationToken);
            if (mobileResult is not null)
            {
                return mobileResult;
            }
        }

        return await IssueActivatedOrFailOpenSignInAsync(
            context,
            result.User,
            result.Organisation,
            request.ClientPlatform ?? "AngularContractor",
            "ContractorRegistrationOtp",
            configuration,
            services,
            failClosedOnDisabledGate: false,
            activated: true,
            cancellationToken);
    }

    private static async Task<IResult> SignInAccount(
        HttpContext context,
        ContractorSignInRequest? request,
        ContractorRegistrationService service,
        IConfiguration configuration,
        IServiceProvider services,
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

        // Platform Admin ALWAYS takes the server-side MFA challenge flow and NEVER gets a direct session
        if (await service.IsPlatformAdminEmailAsync(request.Email, cancellationToken))
        {
            return await AdminAuthEndpoints.StartMfaChallengeAsync(request, service, cancellationToken);
        }

        var result = await service.VerifyCredentialsAsync(request.Email, request.Password, DateTimeOffset.UtcNow, cancellationToken);
        if (!result.Success)
        {
            if (result.Rejection == ContractorRegistrationRejection.RequiresOtpVerification)
            {
                return Results.Ok(new ContractorSignInResponse(
                    Ok: false,
                    RequiresOtp: true,
                    UserId: result.User?.Id,
                    Error: result.ErrorMessage));
            }

            if (result.Rejection == ContractorRegistrationRejection.RequiresPasswordChange)
            {
                return Results.Ok(new ContractorSignInResponse(
                    Ok: false,
                    RequiresPasswordChange: true,
                    UserId: result.User?.Id,
                    Error: result.ErrorMessage));
            }

            return MapOperationFailure(result);
        }

        // Flutter ProjectOwner expects flat MobileOwnerSessionResponse JSON unless Angular explicitly requests AngularContractor
        if (string.Equals(result.User!.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal)
            && !string.Equals(request.ClientPlatform, "AngularContractor", StringComparison.Ordinal))
        {
            return (await ProjectOwnerAuthEndpoints.TryIssueMobileOwnerSessionAsync(
                result.User,
                request.ClientPlatform ?? "FlutterOwner",
                "OwnerMobileSignIn",
                services,
                failClosedOnDisabledGate: true,
                cancellationToken,
                replaceOldestSession: request.ReplaceOldestSession))!;
        }

        return await IssueActivatedOrFailOpenSignInAsync(
            context,
            result.User,
            result.Organisation,
            request.ClientPlatform ?? "AngularContractor",
            "ContractorPasswordSignIn",
            configuration,
            services,
            failClosedOnDisabledGate: true,
            activated: true,
            cancellationToken,
            replaceOldestSession: request.ReplaceOldestSession);
    }

    private static async Task<IResult> StartPasswordRecovery(
        HttpContext context,
        PasswordRecoveryStartRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null || string.IsNullOrWhiteSpace(request.Email))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Registered work email is required.");
        }

        var accepted = await service.StartPasswordRecoveryAsync(request.Email, DateTimeOffset.UtcNow, cancellationToken);
        if (!accepted)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid email", "Enter a valid registered work email.");
        }

        return Results.Ok(new PasswordRecoveryStartResponse(true));
    }

    private static async Task<IResult> VerifyPasswordRecovery(
        HttpContext context,
        PasswordRecoveryVerifyRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Recovery verification payload is required.");
        }

        var otpCode = !string.IsNullOrWhiteSpace(request.Code) ? request.Code : (request.RecoveryCode ?? string.Empty);
        var result = await service.VerifyPasswordRecoveryAsync(
            request.Email,
            otpCode,
            DateTimeOffset.UtcNow,
            cancellationToken);

        if (!result.Success)
        {
            return MapOperationFailure(result);
        }

        return Results.Ok(new PasswordRecoveryVerifyResponse(true));
    }

    private static async Task<IResult> CompletePasswordRecovery(
        HttpContext context,
        PasswordRecoveryCompleteRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Password reset payload is required.");
        }

        var otpCode = !string.IsNullOrWhiteSpace(request.Code) ? request.Code : (request.RecoveryCode ?? string.Empty);
        var result = await service.CompletePasswordRecoveryAsync(
            request.Email,
            otpCode,
            request.NewPassword,
            DateTimeOffset.UtcNow,
            cancellationToken);

        if (!result.Success)
        {
            return MapOperationFailure(result);
        }

        return Results.Ok(new PasswordRecoveryCompleteResponse(true));
    }

    internal static async Task<IResult> IssueActivatedOrFailOpenSignInAsync(
        HttpContext context,
        User user,
        Organisation? organisation,
        string clientPlatform,
        string clientLabel,
        IConfiguration configuration,
        IServiceProvider services,
        bool failClosedOnDisabledGate,
        bool activated,
        CancellationToken cancellationToken,
        bool replaceOldestSession = false)
    {
        var issuanceGate = services.GetService<ISessionIssuanceGate>() ?? new ProductionSessionIssuanceGate();
        var sessionService = services.GetService<ITrustedSessionCreationService>();
        var tokenIssuer = services.GetService<BuildZyncAccessTokenIssuer>();

        if (!issuanceGate.IsIssuanceApproved || sessionService is null || tokenIssuer is null)
        {
            if (failClosedOnDisabledGate)
            {
                return SessionEndpoints.Problem(
                    StatusCodes.Status503ServiceUnavailable,
                    "Session issuance unavailable",
                    "Session issuance is not enabled on this host.");
            }

            return Results.Ok(new ContractorSignInResponse(
                Ok: true,
                Session: null,
                RequiresOtp: false,
                RequiresPasswordChange: false,
                UserId: user.Id,
                RedirectTo: null,
                Error: null,
                Activated: activated));
        }

        var createdSession = await sessionService.CreateSessionAsync(
            new TrustedSessionCreationCommand(
                user.Id,
                clientPlatform,
                DateTimeOffset.UtcNow,
                ServerVerifiedMfaAt: null,
                ClientLabel: clientLabel,
                ReplaceOldestSession: replaceOldestSession),
            cancellationToken);

        if (!createdSession.Success || string.IsNullOrWhiteSpace(createdSession.AccessToken))
        {
            if (failClosedOnDisabledGate)
            {
                if (createdSession.Rejection == SessionCreationRejection.ActiveFamilyLimitReached)
                {
                    return SessionEndpoints.ProblemWithCode(
                        StatusCodes.Status409Conflict,
                        "Active session limit reached",
                        createdSession.Reason ?? "Session family could not be admitted. Active family limit reached.",
                        "SESSION_ACTIVE_FAMILY_LIMIT_REACHED");
                }

                return SessionEndpoints.Problem(
                    StatusCodes.Status503ServiceUnavailable,
                    "Session issuance failed",
                    createdSession.Reason ?? "Unable to establish authenticated session.");
            }

            return Results.Ok(new ContractorSignInResponse(
                Ok: true,
                Session: null,
                RequiresOtp: false,
                RequiresPasswordChange: false,
                UserId: user.Id,
                RedirectTo: null,
                Error: null,
                Activated: activated));
        }

        if (string.Equals(clientPlatform, "AngularContractor", StringComparison.Ordinal))
        {
            AppendBrowserCookies(context, configuration, createdSession.RawRefreshToken!, isAdminSession: false);
        }

        var regService = services.GetService<ContractorRegistrationService>();
        var projectIds = regService is not null
            ? (await regService.FindCurrentUserSummaryAsync(user.Id, cancellationToken))?.ProjectIds ?? Array.Empty<string>()
            : Array.Empty<string>();
        var displayAvatarUrl = await ResolveAvatarDisplayUrlAsync(user.AvatarUrl, context, cancellationToken);

        return Results.Ok(BuildSuccessSignInResponse(user, organisation, projectIds, createdSession, clientPlatform, activated, displayAvatarUrl));
    }

    internal static void AppendBrowserCookies(
        HttpContext context,
        IConfiguration configuration,
        string rawRefreshToken,
        bool isAdminSession = false)
    {
        var refreshCookieOptions = SessionEndpoints.CreateRefreshCookieOptions(configuration);
        var cookieName = isAdminSession ? SessionEndpoints.AdminRefreshCookie : SessionEndpoints.StandardRefreshCookie;
        context.Response.Cookies.Append(cookieName, rawRefreshToken, refreshCookieOptions);

        if (!context.Request.Cookies.ContainsKey(SessionEndpoints.CsrfCookieName))
        {
            var csrfToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var csrfOptions = SessionEndpoints.CreateRefreshCookieOptions(configuration);
            csrfOptions.Expires = DateTimeOffset.UtcNow.AddMinutes(30);
            context.Response.Cookies.Append(SessionEndpoints.CsrfCookieName, csrfToken, csrfOptions);
        }
    }

    internal static async Task<string?> ResolveAvatarDisplayUrlAsync(
        string? rawAvatarUrl,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var trimmed = rawAvatarUrl?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        const string downloadSuffix = "/download-url";
        const string filesPrefix = "/v1/files/";
        if (!trimmed.StartsWith(filesPrefix, StringComparison.OrdinalIgnoreCase)
            || !trimmed.EndsWith(downloadSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var assetId = trimmed[filesPrefix.Length..^downloadSuffix.Length].Trim();
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return null;
        }

        var db = http.RequestServices.GetService<BuildZyncDbContext>();
        var storage = http.RequestServices.GetService<IObjectStorageService>();
        if (db is null || storage is null)
        {
            return trimmed;
        }

        var asset = await db.Set<BuildZync.Domain.Modules.Administration.FileAsset>()
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == assetId && (f.StorageState == "Active" || f.StorageState == "Stored"), cancellationToken);
        if (asset is null)
        {
            return null;
        }

        try
        {
            var fileName = asset.ObjectKey.Split('/').LastOrDefault() ?? "avatar";
            var presigned = await storage.CreatePresignedDownloadAsync(
                new PresignedDownloadRequest(asset.Id, asset.ObjectKey, fileName, asset.MimeType, Inline: true, TimeSpan.FromMinutes(30)),
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(presigned.DownloadUrl))
            {
                var origin = $"{http.Request.Scheme}://{http.Request.Host}";
                return presigned.DownloadUrl.StartsWith('/') ? $"{origin}{presigned.DownloadUrl}" : presigned.DownloadUrl;
            }
        }
        catch
        {
            // Keep stored reference if presigning is temporarily unavailable
        }

        return trimmed;
    }

    internal static ContractorAuthUserDto MapAuthUserDto(
        User user,
        Organisation? organisation,
        IReadOnlyList<string> projectIds,
        string? resolvedAvatarUrl = null) =>
        new(
            Id: user.Id,
            Email: user.Email,
            FullName: user.FullName,
            Role: user.AccountCategory,
            OrganisationId: user.OrganisationId,
            OrganisationName: organisation?.LegalName,
            AssignedProjectIds: projectIds,
            UserId: user.Id,
            PhoneNumber: user.Phone,
            District: user.Address,
            PreferredLanguage: user.PreferredLocale,
            UserCategory: string.Equals(user.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal) ? "OWNER" : user.AccountCategory,
            AvatarUrl: resolvedAvatarUrl ?? user.AvatarUrl);

    private static ContractorSignInResponse BuildSuccessSignInResponse(
        User user,
        Organisation? organisation,
        IReadOnlyList<string> projectIds,
        TrustedSessionCreationResult session,
        string clientPlatform,
        bool activated,
        string? resolvedAvatarUrl = null)
    {
        var redirect = user.AccountCategory switch
        {
            AccountCategories.ContractorPm => "/contractor/dashboard",
            AccountCategories.SiteSupervisor => "/supervisor/dashboard",
            _ => "/owner/dashboard"
        };

        var exposeRefreshInBody = !string.Equals(clientPlatform, "AngularContractor", StringComparison.Ordinal);

        return new ContractorSignInResponse(
            Ok: true,
            Session: new ContractorAuthSessionDto(
                AccessToken: session.AccessToken!,
                RefreshToken: exposeRefreshInBody ? (session.RawRefreshToken ?? string.Empty) : string.Empty,
                ExpiresAt: session.IdleExpiresAt ?? DateTimeOffset.UtcNow.AddMinutes(15),
                User: MapAuthUserDto(user, organisation, projectIds, resolvedAvatarUrl)),
            RequiresOtp: false,
            RequiresPasswordChange: false,
            UserId: user.Id,
            RedirectTo: redirect,
            Error: null,
            Activated: activated);
    }

    internal static IResult MapOperationFailure(ContractorRegistrationOperationResult result) =>
        MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Request rejected.");

    internal static IResult MapRejectionStatus(ContractorRegistrationRejection rejection, string message)
    {
        var status = rejection switch
        {
            ContractorRegistrationRejection.TooManyOtpAttempts or ContractorRegistrationRejection.AccountLocked =>
                StatusCodes.Status429TooManyRequests,
            ContractorRegistrationRejection.AccountSuspendedOrInactive =>
                StatusCodes.Status403Forbidden,
            ContractorRegistrationRejection.InvalidCredentials or ContractorRegistrationRejection.InvalidOtp =>
                StatusCodes.Status401Unauthorized,
            ContractorRegistrationRejection.PasswordReuseNotAllowed =>
                StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status400BadRequest
        };

        return SessionEndpoints.Problem(
            status,
            "Authentication rejected",
            message);
    }
}
