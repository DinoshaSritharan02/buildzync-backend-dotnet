using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.GoogleOidc;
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
    string? PreferredLocale = null);

public static class ContractorAuthEndpoints
{
    public static IEndpointRouteBuilder MapContractorAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/v1/auth");

        auth.MapGet("/me", GetCurrentUser)
            .RequireAuthorization()
            .WithName("GetCurrentAuthenticatedUser")
            .WithSummary("Resolve the canonical BuildZync user profile for the active authenticated session")
            .Produces<ContractorAuthUserDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapGet("/v1/me", GetCurrentUser)
            .RequireAuthorization()
            .WithName("GetCanonicalMeProfile")
            .WithSummary("Resolve canonical user profile for Flutter Owner and web portals")
            .Produces<ContractorAuthUserDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPatch("/v1/me", UpdateCurrentUserProfile)
            .RequireAuthorization()
            .WithName("UpdateCanonicalMeProfile")
            .WithSummary("Update current user profile fields (name, phone, district, preferredLocale)")
            .Produces<ContractorAuthUserDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapGet("/v1/me/linked-identities", GetMyLinkedIdentities)
            .RequireAuthorization()
            .WithName("ListMyLinkedIdentities")
            .WithSummary("List safely redacted external identity links for the current authenticated user")
            .Produces<IReadOnlyList<LinkedExternalIdentityDto>>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/me/linked-identities/google/attempts", CreateMyGoogleLinkAttempt)
            .RequireAuthorization()
            .WithName("CreateMyGoogleLinkAttempt")
            .WithSummary("Start a bounded Google OIDC attempt to link Google to an authenticated Owner or Contractor account")
            .Produces<GoogleAttemptReceipt>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/me/linked-identities/google/complete", CompleteMyGoogleLink)
            .RequireAuthorization()
            .WithName("CompleteMyGoogleLink")
            .WithSummary("Verify a Google proof against a bound link attempt and link issuer+subject without auto-merging")
            .Produces<LinkedExternalIdentityDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapDelete("/v1/me/linked-identities/{identityId}", DeleteMyLinkedIdentity)
            .RequireAuthorization()
            .WithName("RemoveMyLinkedIdentity")
            .WithSummary("Unlink an external identity while enforcing at least one remaining authentication factor")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/contractor/register", RegisterContractor)
            .AllowAnonymous()
            .WithName("RegisterContractorAccount")
            .WithSummary("Register a Contractor PM account and pending organisation with 6-digit email OTP verification")
            .Produces<ContractorRegisterResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/contractor/resend-otp", ResendContractorOtp)
            .AllowAnonymous()
            .WithName("ResendContractorRegistrationOtp")
            .WithSummary("Re-issue a 6-digit verification OTP for a pending contractor registration")
            .Produces<ContractorResendOtpResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/owner/register", RegisterOwner)
            .AllowAnonymous()
            .WithName("RegisterOwnerAccount")
            .WithSummary("Register a Project Owner account with 6-digit email OTP verification")
            .Produces<ContractorRegisterResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/owner/resend-otp", ResendContractorOtp)
            .AllowAnonymous()
            .WithName("ResendOwnerRegistrationOtp")
            .WithSummary("Re-issue a 6-digit verification OTP for a pending Project Owner registration")
            .Produces<ContractorResendOtpResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/mfa/verify", VerifyOtpOrAdminMfa)
            .AllowAnonymous()
            .WithName("VerifyOtpOrAdminMfa")
            .WithSummary("Verify 6-digit registration OTP or Admin MFA challenge and issue session when gate permits")
            .Produces<ContractorSignInResponse>(StatusCodes.Status200OK)
            .Produces<AdminSessionContextResponse>(StatusCodes.Status200OK)
            .Produces<AdminMfaChallengeResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/sign-in", SignInAccount)
            .AllowAnonymous()
            .WithName("SignInAccount")
            .WithSummary("Authenticate Owner, Contractor, Supervisor, or Admin credentials and issue challenge or session")
            .Produces<ContractorSignInResponse>(StatusCodes.Status200OK)
            .Produces<AdminMfaChallengeResponse>(StatusCodes.Status200OK)
            .Produces<MobileOwnerSessionResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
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

        auth.MapPost("/recovery/complete", CompletePasswordRecovery)
            .AllowAnonymous()
            .WithName("CompletePasswordRecovery")
            .WithSummary("Verify 6-digit recovery code, update password, and revoke active sessions")
            .Produces<PasswordRecoveryCompleteResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status429TooManyRequests)
            .RequireCors("BuildZyncSessionBrowser");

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

        var contractorStaff = endpoints.MapGroup("/v1/contractor/supervisors")
            .WithTags("ContractorStaff")
            .RequireAuthorization();

        contractorStaff.MapGet("", GetContractorStaffDirectory)
            .WithName("GetContractorStaffDirectory")
            .WithSummary("List site supervisors, pending invitations, and assignments for the authenticated Contractor PM")
            .Produces<ContractorStaffDirectoryResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        contractorStaff.MapPost("/invite", CreateContractorStaffInvitation)
            .WithName("CreateContractorStaffInvitation")
            .WithSummary("Register a site supervisor and dispatch an email invitation link")
            .Produces<CreateStaffInvitationResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        contractorStaff.MapPost("/{invitationId}/resend", ResendContractorStaffInvitation)
            .WithName("ResendContractorStaffInvitation")
            .WithSummary("Rotate token and resend a pending or expired supervisor invitation email")
            .Produces<ResendStaffInvitationResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        contractorStaff.MapPost("/{targetId}/revoke", RevokeContractorStaffAccess)
            .WithName("RevokeContractorStaffAccess")
            .WithSummary("Revoke a pending supervisor invitation or active supervisor access")
            .Produces(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    private static async Task<string?> ResolveValidatedUserIdAsync(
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

        return Results.Ok(MapAuthUserDto(summary.Value.User, summary.Value.Organisation, summary.Value.ProjectIds));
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

        var name = request?.Name ?? request?.FullName ?? string.Empty;
        var updated = await service.UpdateCurrentUserProfileAsync(
            userId,
            name,
            request?.Phone,
            request?.District,
            request?.PreferredLocale,
            cancellationToken);

        if (updated is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Account unavailable", "Canonical account could not be resolved.");
        }

        return Results.Ok(MapAuthUserDto(updated.Value.User, updated.Value.Organisation, updated.Value.ProjectIds));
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

    private static async Task<IResult> CreateMyGoogleLinkAttempt(
        HttpContext context,
        GoogleLinkAttemptRequest? request,
        IActiveSessionStateResolver stateResolver,
        BuildZyncDbContext db,
        IContractorPasswordHasher passwordHasher,
        GoogleOidcOptions options,
        IOidcLoginAttemptStore attemptStore,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.ClientPlatform))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "ClientPlatform is required.");
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Account unavailable", "Canonical account could not be resolved.");
        }

        if (user.AccountCategory is not (AccountCategories.ProjectOwner or AccountCategories.ContractorPm))
        {
            return SessionEndpoints.Problem(StatusCodes.Status403Forbidden, "Linking forbidden", "Only Owner and Contractor PM accounts can self-link Google identity.");
        }

        var stepUpSecret = !string.IsNullOrWhiteSpace(request.CurrentPassword)
            ? request.CurrentPassword
            : request.RecentAuthProof;
        if (!string.IsNullOrWhiteSpace(stepUpSecret)
            && !string.IsNullOrWhiteSpace(user.PasswordHash)
            && !passwordHasher.VerifyPassword(stepUpSecret, user.PasswordHash))
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Step-up verification failed", "Current password verification failed.");
        }

        var requestedCategory = user.AccountCategory == AccountCategories.ContractorPm
            ? GoogleWireCategories.ContractorPm
            : GoogleWireCategories.Owner;
        var lifetime = TimeSpan.FromSeconds(options.AttemptLifetimeSeconds > 0 ? options.AttemptLifetimeSeconds : 300);
        var audience = options.ResolveAudience(request.ClientPlatform);
        if (!OidcLoginAttemptFactory.TryCreate(
                request.ClientPlatform,
                requestedCategory,
                audience,
                DateTimeOffset.UtcNow,
                lifetime,
                out var attempt,
                out var rejection))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid link attempt", rejection.ToString());
        }

        attemptStore.Add(attempt!);
        return Results.Created(
            $"/v1/me/linked-identities/google/attempts/{attempt!.AttemptId}",
            new GoogleAttemptReceipt(attempt.AttemptId, attempt.State, attempt.Nonce, attempt.ExpiresAt, OidcLoginAttemptFactory.AuthorizationUrl));
    }

    private static async Task<IResult> CompleteMyGoogleLink(
        HttpContext context,
        GoogleLinkCompleteRequest? request,
        IActiveSessionStateResolver stateResolver,
        BuildZyncDbContext db,
        IOidcLoginAttemptStore attemptStore,
        IGoogleIdTokenAuthenticator authenticator,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.AttemptId) || string.IsNullOrWhiteSpace(request.State))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid link request", "AttemptId and State are required.");
        }

        var hasIdToken = !string.IsNullOrWhiteSpace(request.Proof?.IdToken);
        var hasCode = !string.IsNullOrWhiteSpace(request.Proof?.Code);
        if (request.Proof is null || (!hasIdToken && !hasCode) || (hasIdToken && hasCode))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid link request", "Provide exactly one supported proof value.");
        }

        if (hasCode)
        {
            return SessionEndpoints.Problem(StatusCodes.Status403Forbidden, "Code flow not approved", GoogleBindingRejection.CodeFlowNotApproved.ToString());
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Account unavailable", "Canonical account could not be resolved.");
        }

        if (user.AccountCategory is not (AccountCategories.ProjectOwner or AccountCategories.ContractorPm))
        {
            return SessionEndpoints.Problem(StatusCodes.Status403Forbidden, "Linking forbidden", "Only Owner and Contractor PM accounts can self-link Google identity.");
        }

        var now = DateTimeOffset.UtcNow;
        var attempt = attemptStore.Find(request.AttemptId);
        if (attempt is null || attempt.Consumed || now >= attempt.ExpiresAt)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid attempt", "Google linking attempt is missing, expired, or already used.");
        }

        if (!string.Equals(attempt.ClientPlatform, request.ClientPlatform, StringComparison.Ordinal)
            || !SecretDigest.MatchesSecretOrSha256Hex(attempt.State, request.State))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid attempt", "Google linking state or client platform mismatch.");
        }

        var validation = await authenticator.ValidateAsync(
            request.Proof.IdToken!,
            attempt.ExpectedAudience,
            attempt.Nonce,
            now,
            cancellationToken);
        if (!validation.Accepted || validation.Subject is null)
        {
            var failureStatus = validation.Failure switch
            {
                GoogleIdTokenFailure.SigningKeysUnavailable => StatusCodes.Status503ServiceUnavailable,
                GoogleIdTokenFailure.InvalidIssuer or GoogleIdTokenFailure.InvalidAudience or GoogleIdTokenFailure.Expired or GoogleIdTokenFailure.InvalidSignature or GoogleIdTokenFailure.UnsupportedAlgorithm => StatusCodes.Status401Unauthorized,
                _ => StatusCodes.Status400BadRequest
            };
            return SessionEndpoints.Problem(failureStatus, "Google proof rejected", validation.Failure.ToString());
        }

        var subject = validation.Subject;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Proof.IdToken!)));
        if (!attemptStore.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Replay rejected", "Google linking attempt or proof was already consumed.");
        }

        var subjectConflict = await db.Set<UserExternalIdentity>()
            .AsNoTracking()
            .AnyAsync(x => x.Issuer == subject.Issuer && x.Subject == subject.Subject, cancellationToken);
        if (subjectConflict)
        {
            return SessionEndpoints.Problem(StatusCodes.Status409Conflict, "Google identity conflict", "This Google identity is already linked.");
        }

        var userAlreadyLinked = await db.Set<UserExternalIdentity>()
            .AsNoTracking()
            .AnyAsync(x => x.UserId == user.Id && x.ProviderCode == "google" && x.LinkStatus == "Active", cancellationToken);
        if (userAlreadyLinked)
        {
            return SessionEndpoints.Problem(StatusCodes.Status409Conflict, "Google identity conflict", "An active Google identity is already linked to this account.");
        }

        var identity = new UserExternalIdentity
        {
            Id = "idn_" + Guid.NewGuid().ToString("N"),
            UserId = user.Id,
            ProviderCode = "google",
            Issuer = subject.Issuer,
            Subject = subject.Subject,
            EmailAtLink = subject.Email,
            EmailVerifiedAtLink = subject.EmailVerified,
            LinkMethod = "authenticated_link",
            LinkedByUserId = user.Id,
            LinkedAt = now,
            LastAuthenticatedAt = now,
            LinkStatus = "Active"
        };

        await db.Set<UserExternalIdentity>().AddAsync(identity, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new LinkedExternalIdentityDto(
            identity.Id,
            identity.ProviderCode,
            identity.EmailAtLink,
            identity.LinkMethod,
            identity.LinkStatus,
            identity.LinkedAt,
            identity.LastAuthenticatedAt));
    }

    private static async Task<IResult> RegisterContractor(
        HttpContext context,
        ContractorRegisterRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Registration payload is required.");
        }

        var result = await service.RegisterAsync(
            new ContractorRegisterCommand(
                request.FullName,
                request.Email,
                request.Phone,
                request.LegalName,
                request.District,
                request.Password,
                request.TradingName,
                request.BusinessRegNo,
                request.CidaGrade,
                request.HeadOfficeAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        if (!result.Success)
        {
            var status = result.Rejection switch
            {
                ContractorRegistrationRejection.DuplicateEmail or ContractorRegistrationRejection.DuplicateBusinessRegNo =>
                    StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };

            return SessionEndpoints.Problem(
                status,
                "Contractor registration rejected",
                result.ErrorMessage ?? "Registration failed.");
        }

        return Results.Created(
            $"/v1/auth/contractor/{result.User!.Id}",
            new ContractorRegisterResponse(
                Ok: true,
                RequiresOtp: true,
                Email: result.User.Email,
                UserId: result.User.Id,
                OrganisationId: result.Organisation?.Id,
                VerificationRequired: true));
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

    private static async Task<IResult> ResendContractorOtp(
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
            if (string.Equals(request.Action, "resend", StringComparison.OrdinalIgnoreCase))
            {
                var resent = await service.ResendAdminMfaAsync(request.ChallengeId, DateTimeOffset.UtcNow, cancellationToken);
                if (!resent.Success || resent.User is null || resent.Challenge is null)
                {
                    return MapRejectionStatus(resent.Rejection, resent.ErrorMessage ?? "Unable to resend MFA challenge.");
                }

                return Results.Ok(new AdminMfaChallengeResponse(
                    ChallengeId: resent.Challenge.Id,
                    ExpiresAtUtc: resent.Challenge.ExpiresAt,
                    MaskedEmail: ContractorRegistrationService.MaskEmailAddress(resent.User.Email),
                    ResendAvailableAtUtc: DateTimeOffset.UtcNow.AddSeconds(30)));
            }

            var mfaResult = await service.VerifyAdminMfaAsync(
                request.ChallengeId,
                request.Code ?? string.Empty,
                DateTimeOffset.UtcNow,
                cancellationToken);
            if (!mfaResult.Success || mfaResult.User is null)
            {
                return MapOperationFailure(mfaResult);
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
                    ClientLabel: "PlatformAdminMfa"),
                cancellationToken);

            if (!created.Success || string.IsNullOrWhiteSpace(created.AccessToken))
            {
                return SessionEndpoints.Problem(
                    StatusCodes.Status503ServiceUnavailable,
                    "Session issuance failed",
                    created.Reason ?? "Unable to establish Admin session.");
            }

            AppendBrowserCookies(context, configuration, created.RawRefreshToken!, isAdminSession: true);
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
            var mobileResult = await TryIssueMobileOwnerSessionAsync(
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
            var adminResult = await service.StartAdminSignInMfaAsync(request.Email, request.Password, DateTimeOffset.UtcNow, cancellationToken);
            if (!adminResult.Success || adminResult.User is null || adminResult.Challenge is null)
            {
                return MapRejectionStatus(adminResult.Rejection, adminResult.ErrorMessage ?? "Authentication rejected.");
            }

            return Results.Ok(new AdminMfaChallengeResponse(
                ChallengeId: adminResult.Challenge.Id,
                ExpiresAtUtc: adminResult.Challenge.ExpiresAt,
                MaskedEmail: ContractorRegistrationService.MaskEmailAddress(adminResult.User.Email),
                ResendAvailableAtUtc: DateTimeOffset.UtcNow.AddSeconds(30)));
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
            return (await TryIssueMobileOwnerSessionAsync(
                result.User,
                request.ClientPlatform ?? "FlutterOwner",
                "OwnerMobileSignIn",
                services,
                failClosedOnDisabledGate: true,
                cancellationToken))!;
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
            cancellationToken);
    }

    private static async Task<IResult?> TryIssueMobileOwnerSessionAsync(
        User user,
        string clientPlatform,
        string clientLabel,
        IServiceProvider services,
        bool failClosedOnDisabledGate,
        CancellationToken cancellationToken)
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
                ClientLabel: clientLabel),
            cancellationToken);

        if (!created.Success || string.IsNullOrWhiteSpace(created.AccessToken))
        {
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
            return MapOperationFailure(result);
        }

        return await IssueActivatedOrFailOpenSignInAsync(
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

            return MapOperationFailure(result);
        }

        return await IssueActivatedOrFailOpenSignInAsync(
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
        CancellationToken cancellationToken)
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
                ClientLabel: clientLabel),
            cancellationToken);

        if (!createdSession.Success || string.IsNullOrWhiteSpace(createdSession.AccessToken))
        {
            if (failClosedOnDisabledGate)
            {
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

        return Results.Ok(BuildSuccessSignInResponse(user, organisation, projectIds, createdSession, clientPlatform, activated));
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

    internal static ContractorAuthUserDto MapAuthUserDto(
        User user,
        Organisation? organisation,
        IReadOnlyList<string> projectIds) =>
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
            UserCategory: string.Equals(user.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal) ? "OWNER" : user.AccountCategory);

    private static ContractorSignInResponse BuildSuccessSignInResponse(
        User user,
        Organisation? organisation,
        IReadOnlyList<string> projectIds,
        TrustedSessionCreationResult session,
        string clientPlatform,
        bool activated)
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
                User: MapAuthUserDto(user, organisation, projectIds)),
            RequiresOtp: false,
            RequiresPasswordChange: false,
            UserId: user.Id,
            RedirectTo: redirect,
            Error: null,
            Activated: activated);
    }

    private static IResult MapOperationFailure(ContractorRegistrationOperationResult result) =>
        MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Request rejected.");

    private static IResult MapRejectionStatus(ContractorRegistrationRejection rejection, string message)
    {
        var status = rejection switch
        {
            ContractorRegistrationRejection.TooManyOtpAttempts or ContractorRegistrationRejection.AccountLocked =>
                StatusCodes.Status429TooManyRequests,
            ContractorRegistrationRejection.AccountSuspendedOrInactive =>
                StatusCodes.Status403Forbidden,
            ContractorRegistrationRejection.InvalidCredentials or ContractorRegistrationRejection.InvalidOtp =>
                StatusCodes.Status401Unauthorized,
            _ => StatusCodes.Status400BadRequest
        };

        return SessionEndpoints.Problem(
            status,
            "Authentication rejected",
            message);
    }

    private static async Task<IResult> GetContractorStaffDirectory(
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

        var now = DateTimeOffset.UtcNow;
        var result = await service.ListOrganisationStaffAsync(userId, cancellationToken);
        if (!result.Success)
        {
            return MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to load contractor staff.");
        }

        var projectMap = result.Projects.ToDictionary(p => p.Id, p => p, StringComparer.Ordinal);
        var userMap = result.StaffUsers.ToDictionary(u => u.Id, u => u, StringComparer.Ordinal);
        var assignmentDtos = result.Assignments
            .Select(a => new ContractorStaffAssignmentDto(
                Id: a.Id,
                SupervisorId: a.UserId,
                ProjectId: a.ProjectId,
                ProjectName: projectMap.TryGetValue(a.ProjectId, out var proj) ? proj.Title : a.ProjectId,
                AssignedAt: a.AssignedAt,
                AssignedBy: result.PmUser?.FullName ?? "Contractor PM",
                IsActive: a.IsActive,
                GrantedPermissions: new[] { "attendance", "dailyReports", "tasks", "gatePass", "siteIssues" }))
            .ToList();

        var seenUserIds = new HashSet<string>(StringComparer.Ordinal);
        var supervisors = new List<ContractorSupervisorDto>();
        foreach (var invite in result.Invitations)
        {
            BuildZync.Domain.Modules.Identity.User? linkedUser = null;
            if (!string.IsNullOrWhiteSpace(invite.AcceptedUserId) && userMap.TryGetValue(invite.AcceptedUserId, out var foundUser))
            {
                linkedUser = foundUser;
                seenUserIds.Add(foundUser.Id);
            }

            var status = MapInvitationStatus(invite, linkedUser, now);
            var userAssignments = linkedUser is null
                ? new List<ContractorStaffAssignmentDto>()
                : assignmentDtos.Where(a => string.Equals(a.SupervisorId, linkedUser.Id, StringComparison.Ordinal) && a.IsActive).ToList();

            supervisors.Add(new ContractorSupervisorDto(
                Id: invite.Id,
                FullName: linkedUser?.FullName ?? invite.FullName,
                Email: linkedUser?.Email ?? invite.Email,
                PhoneNumber: linkedUser?.Phone ?? invite.Phone,
                Role: linkedUser?.AccountCategory ?? invite.Role,
                Status: status,
                InvitationDeliveryStatus: "Delivered",
                InvitedAt: invite.CreatedAt,
                ExpiresAt: invite.ExpiresAt,
                LastLoginAt: linkedUser?.LastLoginAt,
                AssignedProjectIds: userAssignments.Select(a => a.ProjectId).ToList(),
                AssignedProjectNames: userAssignments.Select(a => a.ProjectName).ToList(),
                UserId: linkedUser?.Id));
        }

        foreach (var staffUser in result.StaffUsers.Where(u => !seenUserIds.Contains(u.Id)))
        {
            var userAssignments = assignmentDtos
                .Where(a => string.Equals(a.SupervisorId, staffUser.Id, StringComparison.Ordinal) && a.IsActive)
                .ToList();

            supervisors.Add(new ContractorSupervisorDto(
                Id: staffUser.Id,
                FullName: staffUser.FullName,
                Email: staffUser.Email,
                PhoneNumber: staffUser.Phone,
                Role: staffUser.AccountCategory,
                Status: staffUser.AccountState == AccountStates.Active ? "Active" : "Revoked",
                InvitationDeliveryStatus: "Delivered",
                InvitedAt: now,
                ExpiresAt: now.AddDays(7),
                LastLoginAt: staffUser.LastLoginAt,
                AssignedProjectIds: userAssignments.Select(a => a.ProjectId).ToList(),
                AssignedProjectNames: userAssignments.Select(a => a.ProjectName).ToList(),
                UserId: staffUser.Id));
        }

        var assignableProjects = result.Projects
            .Select(p => new ContractorAssignableProjectDto(
                Id: p.Id,
                Title: p.Title,
                Code: p.ProjectCode,
                District: p.District,
                Status: p.Status))
            .ToList();

        return Results.Ok(new ContractorStaffDirectoryResponse(
            Ok: true,
            Supervisors: supervisors,
            Assignments: assignmentDtos,
            AssignableProjects: assignableProjects));
    }

    private static async Task<IResult> CreateContractorStaffInvitation(
        HttpContext context,
        CreateStaffInvitationRequest? request,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Supervisor registration payload is required.");
        }

        var now = DateTimeOffset.UtcNow;
        var activationBaseUrl = ResolveActivationBaseUrl(context, configuration);
        var result = await service.CreateStaffInvitationAsync(
            userId,
            request.FullName,
            request.Email,
            request.PhoneNumber,
            request.Role,
            request.AssignedProjectIds,
            activationBaseUrl,
            now,
            cancellationToken);

        if (!result.Success || result.Invitation is null)
        {
            if (result.Rejection == ContractorRegistrationRejection.DuplicateEmail)
            {
                return SessionEndpoints.Problem(StatusCodes.Status409Conflict, "Supervisor already exists", result.ErrorMessage ?? "Conflict.");
            }

            return MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to create staff invitation.");
        }

        var inv = result.Invitation;
        var projectIds = result.MatchedProjects.Count > 0
            ? result.MatchedProjects.Select(p => p.Id).ToList()
            : (request.AssignedProjectIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>());
        var projectNames = result.MatchedProjects.Count > 0
            ? result.MatchedProjects.Select(p => p.Title).ToList()
            : projectIds;

        var dto = new ContractorSupervisorDto(
            Id: inv.Id,
            FullName: inv.FullName,
            Email: inv.Email,
            PhoneNumber: inv.Phone,
            Role: inv.Role,
            Status: "PendingInvite",
            InvitationDeliveryStatus: "Delivered",
            InvitedAt: inv.CreatedAt,
            ExpiresAt: inv.ExpiresAt,
            LastLoginAt: null,
            AssignedProjectIds: projectIds,
            AssignedProjectNames: projectNames,
            UserId: null);

        return Results.Ok(new CreateStaffInvitationResponse(Ok: true, Supervisor: dto, Assignments: Array.Empty<ContractorStaffAssignmentDto>()));
    }

    private static async Task<IResult> ResendContractorStaffInvitation(
        HttpContext context,
        string invitationId,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var now = DateTimeOffset.UtcNow;
        var activationBaseUrl = ResolveActivationBaseUrl(context, configuration);
        var result = await service.ResendStaffInvitationAsync(userId, invitationId, activationBaseUrl, now, cancellationToken);
        if (!result.Success || result.Invitation is null)
        {
            return MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to resend staff invitation.");
        }

        var inv = result.Invitation;
        var dto = new ContractorSupervisorDto(
            Id: inv.Id,
            FullName: inv.FullName,
            Email: inv.Email,
            PhoneNumber: inv.Phone,
            Role: inv.Role,
            Status: "PendingInvite",
            InvitationDeliveryStatus: "Delivered",
            InvitedAt: inv.CreatedAt,
            ExpiresAt: inv.ExpiresAt,
            LastLoginAt: null,
            AssignedProjectIds: Array.Empty<string>(),
            AssignedProjectNames: Array.Empty<string>(),
            UserId: null);

        return Results.Ok(new ResendStaffInvitationResponse(Ok: true, Supervisor: dto));
    }

    private static async Task<IResult> RevokeContractorStaffAccess(
        HttpContext context,
        string targetId,
        RevokeStaffAccessRequest? request,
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

        var now = DateTimeOffset.UtcNow;
        var result = await service.RevokeStaffAccessAsync(userId, targetId, request?.Reason ?? string.Empty, now, cancellationToken);
        if (!result.Success)
        {
            return MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to revoke staff access.");
        }

        return Results.Ok(new { ok = true });
    }

    private static string ResolveActivationBaseUrl(HttpContext context, IConfiguration configuration)
    {
        var configured = configuration["BuildZync:ContractorWebOrigin"]?.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.TrimEnd('/');
        }

        var origin = context.Request.Headers.Origin.FirstOrDefault()?.Trim();
        if (!string.IsNullOrWhiteSpace(origin) && Uri.TryCreate(origin, UriKind.Absolute, out _))
        {
            return origin.TrimEnd('/');
        }

        return "http://localhost:4200";
    }

    private static string MapInvitationStatus(
        BuildZync.Domain.Modules.Organisations.StaffInvitation invite,
        BuildZync.Domain.Modules.Identity.User? linkedUser,
        DateTimeOffset now)
    {
        if (string.Equals(invite.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
        {
            return "Revoked";
        }

        if (string.Equals(invite.Status, "Accepted", StringComparison.OrdinalIgnoreCase))
        {
            return linkedUser is not null && linkedUser.AccountState != AccountStates.Active
                ? "Revoked"
                : "Active";
        }

        return invite.ExpiresAt <= now ? "Expired" : "PendingInvite";
    }
}
