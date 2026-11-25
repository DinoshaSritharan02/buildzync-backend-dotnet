using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BuildZync.Api.Endpoints.Identity;

public static class GoogleAuthEndpoints
{
    public static IEndpointRouteBuilder MapGoogleAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/v1/auth/google");

        group.MapPost("/attempts", CreateAttempt)
            .WithName("CreateGoogleAttempt")
            .WithSummary("Create short-lived one-time Google OIDC login attempt")
            .Produces<GoogleAttemptReceipt>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/exchange", ExchangeProof)
            .WithName("ExchangeGoogleProof")
            .WithSummary("Validate Google token against one-time attempt")
            .Produces<GoogleExchangeResult>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static IResult CreateAttempt(
        GoogleAttemptRequest request,
        GoogleOidcOptions options,
        IOidcLoginAttemptStore attemptStore)
    {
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
        GoogleExchangeRequest request,
        GoogleIdentityBindingService bindingService)
    {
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

        var decision = await bindingService.ExchangeAsync(command);

        if (decision.Outcome == GoogleBindingOutcome.Rejected)
        {
            var statusCode = MapRejectionStatus(decision.Rejection);
            return Results.Problem(
                statusCode: statusCode,
                title: "Google authentication rejected",
                detail: decision.Rejection.ToString());
        }

        return decision.Outcome switch
        {
            GoogleBindingOutcome.ExistingAccount => Results.Ok(new GoogleExchangeResult(
                "Authenticated",
                Session: null,
                OnboardingTicket: null,
                ExpiresAt: null)),

            GoogleBindingOutcome.OnboardingRequired => Results.Ok(new GoogleExchangeResult(
                "OnboardingRequired",
                Session: null,
                OnboardingTicket: decision.OnboardingTicket?.TicketId,
                ExpiresAt: decision.OnboardingTicket?.ExpiresAt)),

            GoogleBindingOutcome.AccountLinkRequired => Results.Ok(new GoogleExchangeResult(
                "AccountLinkRequired",
                Session: null,
                OnboardingTicket: null,
                ExpiresAt: null)),

            _ => Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown outcome")
        };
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
