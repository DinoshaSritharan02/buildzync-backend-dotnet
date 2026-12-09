using System.Security.Cryptography;
using BuildZync.Api.Authentication;
using BuildZync.Application.Identity.GoogleOidc;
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

public static class GoogleAuthEndpoints
{
    public static IEndpointRouteBuilder MapGoogleAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/v1/auth/google")
            .WithTags("Shared - Auth & Profile");

        group.MapGet("/config", GetClientConfig)
            .AllowAnonymous()
            .WithName("GetGoogleClientConfig")
            .WithSummary("Expose configured public Google OAuth Client IDs and availability for web and mobile clients")
            .Produces<GoogleClientConfigResponse>(StatusCodes.Status200OK)
            .RequireCors("BuildZyncSessionBrowser");

        group.MapPost("/attempts", CreateAttempt)
            .AllowAnonymous()
            .WithName("CreateGoogleAttempt")
            .WithSummary("Create short-lived one-time Google OIDC login attempt")
            .Produces<GoogleAttemptReceipt>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .RequireCors("BuildZyncSessionBrowser");

        group.MapPost("/exchange", ExchangeProof)
            .AllowAnonymous()
            .WithName("ExchangeGoogleProof")
            .WithSummary("Validate Google token against one-time attempt and issue session when enabled")
            .Produces<GoogleExchangeResult>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        group.MapPost("/onboarding/complete", CompleteOnboarding)
            .AllowAnonymous()
            .WithName("CompleteGoogleOnboarding")
            .WithSummary("Redeem a verified Google onboarding ticket to create a canonical Owner or Contractor account")
            .Produces<ContractorAuthSessionDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    private static IResult GetClientConfig(
        HttpContext context,
        GoogleOidcOptions options,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        NoStore(context.Response);
        var liveDevEnabled = environment.IsDevelopment()
            && configuration.GetValue<bool>("BuildZync:LocalDev:EnableLiveGoogleOidc");
        var liveProviderEnabled = configuration.GetValue<bool>("BuildZync:GoogleOidc:EnableLiveProvider");
        var enabled = liveDevEnabled || liveProviderEnabled || GoogleOidcProductionGate.LiveProviderDecisionsApproved;
        var contractorClientId = IsRealGoogleClientId(options.ContractorAngularAudience)
            ? options.ContractorAngularAudience!.Trim()
            : null;
        var ownerClientId = IsRealGoogleClientId(options.OwnerFlutterAudience)
            ? options.OwnerFlutterAudience!.Trim()
            : null;

        return Results.Ok(new GoogleClientConfigResponse(
            Enabled: enabled && (!string.IsNullOrWhiteSpace(contractorClientId) || !string.IsNullOrWhiteSpace(ownerClientId)),
            ContractorClientId: contractorClientId,
            OwnerClientId: ownerClientId));
    }

    private static bool IsRealGoogleClientId(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Trim().EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static IResult CreateAttempt(
        HttpContext context,
        GoogleAttemptRequest request,
        GoogleOidcOptions options,
        IOidcLoginAttemptStore attemptStore)
    {
        NoStore(context.Response);
        if (request is null)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad Request", detail: "Request body cannot be null.");
        }

        var lifetime = TimeSpan.FromSeconds(options.AttemptLifetimeSeconds > 0 ? options.AttemptLifetimeSeconds : 300);
        var audience = options.ResolveAudience(request.ClientPlatform);

        if (!OidcLoginAttemptFactory.TryCreate(
            request.ClientPlatform,
            request.RequestedCategory,
            audience,
            DateTimeOffset.UtcNow,
            lifetime,
            out var attempt,
            out var rejection))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid attempt request",
                detail: rejection.ToString());
        }

        attemptStore.Add(attempt!);

        var receipt = new GoogleAttemptReceipt(
            attempt!.AttemptId,
            attempt.State,
            attempt.Nonce,
            attempt.ExpiresAt,
            OidcLoginAttemptFactory.AuthorizationUrl);

        return Results.Created($"/v1/auth/google/attempts/{attempt.AttemptId}", receipt);
    }

    private static async Task<IResult> ExchangeProof(
        HttpContext context,
        GoogleExchangeRequest request,
        GoogleIdentityBindingService bindingService,
        IConfiguration configuration,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        NoStore(context.Response);
        if (request is null || string.IsNullOrWhiteSpace(request.AttemptId) || string.IsNullOrWhiteSpace(request.State))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid exchange request",
                detail: "Attempt ID and State are required.");
        }

        var hasIdToken = !string.IsNullOrWhiteSpace(request.Proof?.IdToken);
        var hasCode = !string.IsNullOrWhiteSpace(request.Proof?.Code);
        if (request.Proof is null || (!hasIdToken && !hasCode) || (hasIdToken && hasCode))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid exchange request",
                detail: "Provide exactly one supported proof value.");
        }

        GooglePresentedProof proof = !string.IsNullOrWhiteSpace(request.Proof.IdToken)
            ? new GooglePresentedProof.IdToken(request.Proof.IdToken)
            : new GooglePresentedProof.AuthorizationCode(
                request.Proof.Code ?? "",
                request.Proof.CodeVerifier ?? "",
                request.Proof.RedirectUri ?? "");

        var command = new GoogleExchangeCommand(
            request.AttemptId,
            request.State,
            request.ClientPlatform,
            null,
            proof,
            DateTimeOffset.UtcNow);

        var decision = await bindingService.ExchangeAsync(command, cancellationToken);

        if (decision.Outcome == GoogleBindingOutcome.Rejected)
        {
            var statusCode = MapRejectionStatus(decision.Rejection);
            var detail = decision.Rejection is GoogleBindingRejection.AccountSuspended
                or GoogleBindingRejection.AccountDeactivated
                ? "Account is not active."
                : decision.Rejection.ToString();
            return Results.Problem(
                statusCode: statusCode,
                title: "Google authentication rejected",
                detail: detail);
        }

        if (decision.Outcome == GoogleBindingOutcome.OnboardingRequired)
        {
            return Results.Ok(new GoogleExchangeResult(
                "OnboardingRequired",
                Session: null,
                OnboardingTicket: decision.OnboardingTicket?.TicketId,
                ExpiresAt: decision.OnboardingTicket?.ExpiresAt,
                Email: decision.OnboardingTicket?.EmailAtProof,
                FullName: decision.FullName));
        }

        if (decision.Outcome == GoogleBindingOutcome.AccountLinkRequired)
        {
            return Results.Ok(new GoogleExchangeResult(
                "AccountLinkRequired",
                Session: null,
                OnboardingTicket: null,
                ExpiresAt: null));
        }

        if (decision.Outcome == GoogleBindingOutcome.ExistingAccount)
        {
            var issuanceGate = services.GetService<ISessionIssuanceGate>() ?? new ProductionSessionIssuanceGate();
            var sessionService = services.GetService<ITrustedSessionCreationService>();
            var tokenIssuer = services.GetService<BuildZyncAccessTokenIssuer>();

            // Production security gate check: fail closed without creating orphaned session families
            if (!issuanceGate.IsIssuanceApproved || sessionService is null || tokenIssuer is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Session issuance unavailable",
                    detail: "Session issuance is not enabled on this host.");
            }

            var isContractorPlatform = string.Equals(request.ClientPlatform, GoogleClientPlatforms.AngularContractor, StringComparison.Ordinal);
            var isOwnerPlatform = string.Equals(request.ClientPlatform, GoogleClientPlatforms.FlutterOwner, StringComparison.Ordinal);

            if (isOwnerPlatform && !string.Equals(decision.AccountCategory, AccountCategories.ProjectOwner, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(decision.AccountCategory, GoogleWireCategories.Owner, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Category rejected",
                    detail: "Account is not eligible for Owner mobile session.");
            }

            if (isContractorPlatform && !string.Equals(decision.AccountCategory, AccountCategories.ContractorPm, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(decision.AccountCategory, GoogleWireCategories.ContractorPm, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Category rejected",
                    detail: "Account is not eligible for Contractor web session.");
            }

            var sessionCommand = new TrustedSessionCreationCommand(
                decision.UserId!,
                request.ClientPlatform,
                DateTimeOffset.UtcNow,
                ServerVerifiedMfaAt: null,
                ClientLabel: request.ClientPlatform,
                ReplaceOldestSession: request.ReplaceOldestSession);

            var sessionResult = await sessionService.CreateSessionAsync(sessionCommand, cancellationToken);
            if (!sessionResult.Success)
            {
                return MapSessionFailure(sessionResult);
            }

            if (string.IsNullOrWhiteSpace(sessionResult.AccessToken))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Session issuance unavailable",
                    detail: "Token issuance failed after session creation.");
            }

            GoogleAuthSessionDto sessionPayload;
            if (isContractorPlatform)
            {
                var refreshCookieOptions = CreateRefreshCookieOptions(configuration);
                context.Response.Cookies.Append(SessionEndpoints.StandardRefreshCookie, sessionResult.RawRefreshToken!, refreshCookieOptions);

                if (!context.Request.Cookies.ContainsKey(SessionEndpoints.CsrfCookieName))
                {
                    var csrfToken = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
                    var csrfCookieOptions = CreateRefreshCookieOptions(configuration);
                    csrfCookieOptions.Expires = DateTimeOffset.UtcNow.AddMinutes(30);
                    context.Response.Cookies.Append(SessionEndpoints.CsrfCookieName, csrfToken, csrfCookieOptions);
                }

                sessionPayload = new GoogleAuthSessionDto(
                    AccessToken: sessionResult.AccessToken,
                    RefreshToken: null,
                    TokenType: "Bearer",
                    ExpiresAt: sessionResult.IdleExpiresAt ?? DateTimeOffset.UtcNow.AddHours(2),
                    UserId: decision.UserId!,
                    Email: decision.Email ?? "",
                    FullName: decision.FullName ?? "",
                    UserCategory: decision.AccountCategory ?? AccountCategories.ContractorPm,
                    User: new GoogleAuthUserDto(
                        decision.UserId!,
                        decision.Email ?? "",
                        decision.FullName ?? "",
                        decision.AccountCategory ?? AccountCategories.ContractorPm,
                        decision.OrganisationId));
            }
            else
            {
                var normalizedCategory = string.Equals(decision.AccountCategory, AccountCategories.ProjectOwner, StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(decision.AccountCategory)
                    ? "OWNER"
                    : decision.AccountCategory;
                sessionPayload = new GoogleAuthSessionDto(
                    AccessToken: sessionResult.AccessToken,
                    RefreshToken: sessionResult.RawRefreshToken,
                    TokenType: "Bearer",
                    ExpiresAt: sessionResult.IdleExpiresAt ?? DateTimeOffset.UtcNow.AddHours(2),
                    UserId: decision.UserId!,
                    Email: decision.Email ?? "",
                    FullName: decision.FullName ?? "",
                    UserCategory: normalizedCategory,
                    User: new GoogleAuthUserDto(
                        decision.UserId!,
                        decision.Email ?? "",
                        decision.FullName ?? "",
                        normalizedCategory));
            }

            NoStore(context.Response);
            return Results.Ok(new GoogleExchangeResult(
                Outcome: "Authenticated",
                Session: sessionPayload,
                OnboardingTicket: null,
                ExpiresAt: sessionPayload.ExpiresAt));
        }

        return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown outcome");
    }

    private static async Task<IResult> CompleteOnboarding(
        HttpContext context,
        GoogleCompleteOnboardingRequest? request,
        EfGoogleOnboardingDirectory directory,
        IConfiguration configuration,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null || string.IsNullOrWhiteSpace(request.OnboardingTicket))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Onboarding ticket is required.");
        }

        var ticketLookup = await directory.FindTicketAsync(request.OnboardingTicket, cancellationToken);
        if (ticketLookup is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid onboarding ticket", "Onboarding ticket is invalid, expired, or already used.");
        }

        var issuanceGate = services.GetService<ISessionIssuanceGate>() ?? new ProductionSessionIssuanceGate();
        var sessionService = services.GetService<ITrustedSessionCreationService>();
        var tokenIssuer = services.GetService<BuildZyncAccessTokenIssuer>();
        if (!issuanceGate.IsIssuanceApproved || sessionService is null || tokenIssuer is null)
        {
            return SessionEndpoints.Problem(
                StatusCodes.Status503ServiceUnavailable,
                "Session issuance unavailable",
                "Session issuance is not enabled on this host.");
        }

        var (ticket, platform) = ticketLookup.Value;
        var resolvedFullName = request.Profile?.FullName ?? request.FullName ?? string.Empty;
        var resolvedEmail = ticket.EmailAtProof ?? request.Email ?? string.Empty;
        var resolvedPhone = request.Profile?.PhoneNumber ?? request.Phone;
        resolvedPhone = string.IsNullOrWhiteSpace(resolvedPhone) ? "+94000000000" : resolvedPhone.Trim();
        var resolvedDistrict = request.Profile?.District ?? request.District;
        resolvedDistrict = string.IsNullOrWhiteSpace(resolvedDistrict) ? "Colombo" : resolvedDistrict.Trim();
        var now = DateTimeOffset.UtcNow;

        string? passwordHash = null;
        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            if (request.Password.Trim().Length < 8)
            {
                return SessionEndpoints.Problem(
                    StatusCodes.Status400BadRequest,
                    "Invalid password",
                    "Password must be at least 8 characters long.");
            }

            var passwordHasher = services.GetService<IContractorPasswordHasher>();
            if (passwordHasher is not null)
            {
                passwordHash = passwordHasher.HashPassword(request.Password);
            }
        }

        OnboardingResult onboardingResult;
        if (string.Equals(ticket.RequestedCategory, GoogleWireCategories.Owner, StringComparison.Ordinal)
            || string.Equals(request.UserCategory, GoogleWireCategories.Owner, StringComparison.OrdinalIgnoreCase))
        {
            onboardingResult = OnboardingService.CompleteOwner(
                new OwnerOnboardingCommand(ticket, resolvedFullName, resolvedEmail, resolvedPhone, now),
                directory);
        }
        else
        {
            var legalName = string.IsNullOrWhiteSpace(request.LegalCompanyName) ? resolvedFullName : request.LegalCompanyName.Trim();
            var tradingName = string.IsNullOrWhiteSpace(request.TradingName) ? legalName : request.TradingName.Trim();
            var brn = string.IsNullOrWhiteSpace(request.BusinessRegNo)
                ? "BRN-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant()
                : request.BusinessRegNo.Trim().ToUpperInvariant();
            var cida = string.IsNullOrWhiteSpace(request.CidaGrade) ? "Pending" : request.CidaGrade.Trim();
            var headOffice = string.IsNullOrWhiteSpace(request.HeadOfficeAddress) ? resolvedDistrict : request.HeadOfficeAddress.Trim();

            onboardingResult = OnboardingService.CompleteContractor(
                new ContractorOnboardingCommand(
                    ticket,
                    resolvedFullName,
                    resolvedEmail,
                    resolvedPhone,
                    legalName,
                    tradingName,
                    brn,
                    cida,
                    resolvedDistrict,
                    headOffice,
                    now),
                directory);
        }

        if (!onboardingResult.Created || onboardingResult.User is null)
        {
            var status = onboardingResult.Rejection switch
            {
                OnboardingRejection.CategoryRejected or OnboardingRejection.ClientRoleRejected => StatusCodes.Status403Forbidden,
                OnboardingRejection.DuplicateOrganisation or OnboardingRejection.DuplicateSubject or OnboardingRejection.EmailCollision =>
                    StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };
            return SessionEndpoints.Problem(status, "Onboarding rejected", onboardingResult.Rejection.ToString());
        }

        await directory.ActivateOnboardedUserAsync(
            onboardingResult.User.Id,
            resolvedDistrict,
            request.Profile?.PreferredLanguage,
            DateTimeOffset.UtcNow,
            cancellationToken,
            passwordHash);

        var clientPlatform = request.ClientPlatform ?? platform;
        var createdSession = await sessionService.CreateSessionAsync(
            new TrustedSessionCreationCommand(
                onboardingResult.User.Id,
                clientPlatform,
                DateTimeOffset.UtcNow,
                ServerVerifiedMfaAt: null,
                ClientLabel: "GoogleOidcOnboarding"),
            cancellationToken);

        if (!createdSession.Success || string.IsNullOrWhiteSpace(createdSession.AccessToken))
        {
            return SessionEndpoints.Problem(
                StatusCodes.Status503ServiceUnavailable,
                "Session issuance failed",
                createdSession.Reason ?? "Unable to establish authenticated session.");
        }

        var isBrowser = string.Equals(clientPlatform, "AngularContractor", StringComparison.Ordinal);
        if (isBrowser)
        {
            IdentityAuthEndpointHelpers.AppendBrowserCookies(context, configuration, createdSession.RawRefreshToken!);
        }

        if (string.Equals(clientPlatform, "FlutterOwner", StringComparison.Ordinal)
            && !isBrowser)
        {
            return Results.Ok(new MobileOwnerSessionResponse(
                UserId: onboardingResult.User.Id,
                Email: onboardingResult.User.Email,
                FullName: onboardingResult.User.FullName,
                PhoneNumber: onboardingResult.User.Phone,
                District: resolvedDistrict,
                PreferredLanguage: request.Profile?.PreferredLanguage ?? onboardingResult.User.PreferredLocale,
                AccessToken: createdSession.AccessToken!,
                RefreshToken: createdSession.RawRefreshToken ?? string.Empty,
                ExpiresAt: createdSession.IdleExpiresAt ?? DateTimeOffset.UtcNow.AddMinutes(15),
                UserCategory: "OWNER",
                OrganisationId: onboardingResult.User.OrganisationId,
                OrganisationName: onboardingResult.Organisation?.LegalName,
                AssignedProjectIds: Array.Empty<string>()));
        }

        return Results.Ok(new ContractorAuthSessionDto(
            AccessToken: createdSession.AccessToken!,
            RefreshToken: isBrowser ? string.Empty : (createdSession.RawRefreshToken ?? string.Empty),
            ExpiresAt: createdSession.IdleExpiresAt ?? DateTimeOffset.UtcNow.AddMinutes(15),
            User: IdentityAuthEndpointHelpers.MapAuthUserDto(
                onboardingResult.User,
                onboardingResult.Organisation,
                Array.Empty<string>())));
    }

    private static IResult MapSessionFailure(TrustedSessionCreationResult result) => result.Rejection switch
    {
        SessionCreationRejection.ActiveFamilyLimitReached =>
            SessionEndpoints.ProblemWithCode(
                StatusCodes.Status403Forbidden,
                "Session limit exceeded",
                result.Reason ?? "Active session family limit reached.",
                "SESSION_ACTIVE_FAMILY_LIMIT_REACHED"),

        SessionCreationRejection.AccountNotActive =>
            Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Account inactive",
                detail: result.Reason ?? "Account is not active."),

        SessionCreationRejection.IneligibleCategory =>
            Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Ineligible category",
                detail: result.Reason ?? "Account category is not eligible for session creation."),

        SessionCreationRejection.PersistenceFailed =>
            Results.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Persistence failed",
                detail: result.Reason ?? "Session persistence failed."),

        _ =>
            Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Session creation failed",
                detail: result.Reason ?? "Session creation failed.")
    };

    private static CookieOptions CreateRefreshCookieOptions(IConfiguration configuration)
    {
        var sameSite = configuration["BuildZync:Session:SameSite"]?.Trim().ToLowerInvariant() switch
        {
            null or "" or "lax" => SameSiteMode.Lax,
            "strict" => SameSiteMode.Strict,
            "none" => SameSiteMode.None,
            _ => throw new InvalidOperationException("BuildZync:Session:SameSite must be Strict, Lax, or None.")
        };
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = sameSite,
            Path = "/",
            IsEssential = true
        };
    }

    private static void NoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
    }

    private static int MapRejectionStatus(GoogleBindingRejection rejection) => rejection switch
    {
        GoogleBindingRejection.InvalidSignature or
        GoogleBindingRejection.InvalidIssuer or
        GoogleBindingRejection.InvalidAudience or
        GoogleBindingRejection.ExpiredProof or
        GoogleBindingRejection.UnsupportedAlgorithm => StatusCodes.Status401Unauthorized,

        GoogleBindingRejection.AccountSuspended or
        GoogleBindingRejection.AccountDeactivated or
        GoogleBindingRejection.AdminGoogleLoginRejected or
        GoogleBindingRejection.SupervisorSelfRegistrationRejected or
        GoogleBindingRejection.ClientRoleRejected or
        GoogleBindingRejection.CodeFlowNotApproved => StatusCodes.Status403Forbidden,

        GoogleBindingRejection.ProviderUnavailable => StatusCodes.Status503ServiceUnavailable,

        _ => StatusCodes.Status400BadRequest
    };
}
