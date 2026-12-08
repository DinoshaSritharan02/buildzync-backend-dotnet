using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BuildZync.Api.Endpoints.Identity;

public sealed record RefreshSessionRequest(string? RefreshToken);
public sealed record CsrfBootstrapResponse(string CsrfToken);
public sealed record MobileRefreshSessionResponse(string AccessToken, string RefreshToken, string TokenType, DateTimeOffset ExpiresAt);
public sealed record BrowserRefreshSessionResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt, int ExpiresIn = 900);
public sealed record AdminBrowserRefreshSessionResponse(
    string UserId,
    string Email,
    string FullName,
    string Role,
    bool MfaVerified,
    int TokenVersion,
    DateTimeOffset ExpiresAtUtc,
    string AccountState,
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt);
public sealed record SignOutSessionResponse(string Status);
public sealed record SessionInfoResponse(DateTimeOffset CreatedAt, DateTimeOffset? LastActiveAt, DateTimeOffset IdleExpiresAt, DateTimeOffset FamilyExpiresAt, bool IsCurrent);
public sealed record SessionListResponse(IReadOnlyList<SessionInfoResponse> Sessions);
public sealed record RevokeOtherSessionsResponse(int RevokedCount);

public static class SessionEndpoints
{
    public const string StandardRefreshCookie = "buildzync_refresh";
    public const string AdminRefreshCookie = "buildzync_admin_refresh";
    public const string CsrfCookieName = "buildzync_csrf";
    private const string CsrfHeader = "X-CSRF-Token";

    public static IEndpointRouteBuilder MapBuildZyncSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/v1/auth")
            .WithTags("Shared - Auth & Profile");
        auth.MapGet("/session/csrf", IssueCsrfProof)
            .AllowAnonymous()
            .WithName("BootstrapBuildZyncSessionCsrf")
            .WithSummary("Issue an origin-bound CSRF proof for browser session requests")
            .Produces<CsrfBootstrapResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/session/refresh", Refresh)
            .AllowAnonymous()
            .WithName("RefreshBuildZyncSession")
            .WithSummary("Rotate a BuildZync refresh session")
            .WithDescription("Flutter supplies the refresh credential in JSON. Angular browser clients use only a Secure HttpOnly refresh cookie plus an Origin-bound CSRF token.")
            .Produces<MobileRefreshSessionResponse>(StatusCodes.Status200OK)
            .Produces<BrowserRefreshSessionResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/sign-out", SignOut)
            .RequireAuthorization()
            .WithName("SignOutBuildZyncSession")
            .WithSummary("Revoke the current authenticated session family")
            .Produces<SignOutSessionResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        var me = endpoints.MapGroup("/v1/me/sessions")
            .WithTags("Shared - Auth & Profile")
            .RequireAuthorization();
        me.MapGet("", ListSessions)
            .WithName("ListBuildZyncSessions")
            .WithSummary("List active session families belonging to the authenticated user")
            .Produces<SessionListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");
        me.MapDelete("", RevokeOtherSessions)
            .WithName("RevokeOtherBuildZyncSessions")
            .WithSummary("Revoke other active session families while preserving this family")
            .Produces<RevokeOtherSessionsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    private static IResult IssueCsrfProof(HttpContext context, IConfiguration configuration)
    {
        NoStore(context.Response);
        if (!IsAllowedBrowserOrigin(context, configuration))
        {
            return Problem(StatusCodes.Status403Forbidden, "Browser request rejected", "The request origin is not allowed.");
        }

        var csrfToken = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var csrfCookieOptions = CreateRefreshCookieOptions(configuration);
        csrfCookieOptions.Expires = DateTimeOffset.UtcNow.AddMinutes(30);
        context.Response.Cookies.Append(CsrfCookieName, csrfToken, csrfCookieOptions);
        return Results.Ok(new CsrfBootstrapResponse(csrfToken));
    }

    private static async Task<IResult> Refresh(
        HttpContext context,
        RefreshSessionRequest? request,
        IConfiguration configuration,
        BuildZyncDbContext dbContext,
        IRefreshSessionWorkspace refreshWorkspace,
        IServiceProvider services)
    {
        NoStore(context.Response);
        var standardCookie = context.Request.Cookies[StandardRefreshCookie];
        var adminCookie = context.Request.Cookies[AdminRefreshCookie];
        var browserToken = !string.IsNullOrWhiteSpace(standardCookie) ? standardCookie : adminCookie;
        var cookieSources = (string.IsNullOrWhiteSpace(standardCookie) ? 0 : 1)
            + (string.IsNullOrWhiteSpace(adminCookie) ? 0 : 1);
        var bodyToken = request?.RefreshToken;
        if (cookieSources > 1 || (!string.IsNullOrWhiteSpace(bodyToken) && cookieSources > 0))
        {
            return Problem(StatusCodes.Status400BadRequest, "Invalid refresh request", "Provide exactly one refresh credential source.");
        }

        var browserMode = cookieSources == 1;
        var token = browserMode ? browserToken : bodyToken;
        if (string.IsNullOrWhiteSpace(token) || token.Length < 32 || token.Length > 512)
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session refresh rejected", "The refresh credential is invalid or unavailable.");
        }

        if (browserMode && !IsBrowserRequestAllowed(context, configuration))
        {
            return Problem(StatusCodes.Status403Forbidden, "Browser request rejected", "The request origin or CSRF proof is not allowed.");
        }
        var refreshCookieOptions = browserMode ? CreateRefreshCookieOptions(configuration) : null;

        var issuanceGate = services.GetService<ISessionIssuanceGate>() ?? new ProductionSessionIssuanceGate();
        if (!issuanceGate.IsIssuanceApproved)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "Session refresh unavailable", "Session issuance is not enabled on this host.");
        }

        var issuer = services.GetService<BuildZyncAccessTokenIssuer>();
        if (issuer is null)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "Session refresh unavailable", "The managed signing-key provider is not configured on this host.");
        }

        var now = DateTimeOffset.UtcNow;
        var session = refreshWorkspace.FindByRefreshHash(SecretDigest.Sha256Hex(token));
        if (session is null)
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session refresh rejected", "The refresh credential is invalid or unavailable.");
        }

        var user = await dbContext.Users.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == session.UserId, context.RequestAborted);
        if (user is null)
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session refresh rejected", "The refresh credential is invalid or unavailable.");
        }
        var adminCookieMode = !string.IsNullOrWhiteSpace(adminCookie);
        if ((user.AccountCategory == AccountCategories.PlatformAdmin && (!browserMode || !adminCookieMode))
            || (user.AccountCategory != AccountCategories.PlatformAdmin && adminCookieMode))
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session refresh rejected", "The refresh credential is invalid or unavailable.");
        }
        if (user.AccountState != AccountStates.Active
            || session.UserTokenVersion != user.TokenVersion
            || session.RevokedAt is not null
            || session.ExpiresAt <= now
            || session.FamilyExpiresAt <= now)
        {
            if (user.AccountState != AccountStates.Active || session.UserTokenVersion != user.TokenVersion || session.RevokedAt is not null)
            {
                refreshWorkspace.RevokeFamily(session.UserId, session.FamilyId, now);
            }
            return Problem(StatusCodes.Status401Unauthorized, "Session refresh rejected", "The refresh credential is invalid or unavailable.");
        }
        if (user.AccountCategory == AccountCategories.PlatformAdmin && session.MfaVerifiedAt is null)
        {
            refreshWorkspace.RevokeFamily(session.UserId, session.FamilyId, now);
            return Problem(StatusCodes.Status401Unauthorized, "Session refresh rejected", "The refresh credential is invalid or unavailable.");
        }

        IssuedBuildZyncAccessToken accessToken;
        try
        {
            accessToken = issuer.Issue(new TrustedSessionIdentity(
                user.Id,
                user.AccountCategory,
                user.AccountState,
                session.FamilyId,
                user.AccountCategory != AccountCategories.PlatformAdmin || session.MfaVerifiedAt is not null),
                now);
        }
        catch (InvalidOperationException)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "Session refresh unavailable", "The configured session issuer is not ready.");
        }

        var nextIdleExpiry = SessionFamilyPolicy.IdleExpiry(user.AccountCategory, now, session.FamilyExpiresAt);
        var rotation = RefreshSessionRules.Rotate(new RefreshRotateCommand(
            token,
            user.Id,
            user.AccountState,
            session.UserTokenVersion,
            user.TokenVersion,
            now,
            nextIdleExpiry), refreshWorkspace);
        if (!rotation.Rotated || string.IsNullOrWhiteSpace(rotation.NewRefreshToken))
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session refresh rejected", "The refresh credential is invalid or unavailable.");
        }

        NoStore(context.Response);
        if (browserMode)
        {
            var cookieName = adminCookieMode ? AdminRefreshCookie : StandardRefreshCookie;
            context.Response.Cookies.Append(cookieName, rotation.NewRefreshToken, refreshCookieOptions!);
            if (adminCookieMode)
            {
                return Results.Ok(new AdminBrowserRefreshSessionResponse(
                    UserId: user.Id,
                    Email: user.Email,
                    FullName: user.FullName,
                    Role: user.AccountCategory,
                    MfaVerified: true,
                    TokenVersion: user.TokenVersion,
                    ExpiresAtUtc: accessToken.ExpiresAt,
                    AccountState: user.AccountState,
                    AccessToken: accessToken.Value,
                    TokenType: "Bearer",
                    ExpiresAt: accessToken.ExpiresAt));
            }

            return Results.Ok(new BrowserRefreshSessionResponse(accessToken.Value, "Bearer", accessToken.ExpiresAt));
        }

        return Results.Ok(new MobileRefreshSessionResponse(accessToken.Value, rotation.NewRefreshToken, "Bearer", accessToken.ExpiresAt));
    }

    private static async Task<IResult> SignOut(
        HttpContext context,
        ISessionManagementWorkspace workspace,
        IActiveSessionStateResolver stateResolver,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        NoStore(context.Response);
        if (HasRefreshCookie(context) && !IsBrowserRequestAllowed(context, configuration))
        {
            return Problem(StatusCodes.Status403Forbidden, "Browser request rejected", "The request origin or CSRF proof is not allowed.");
        }

        var refreshCookieOptions = CreateRefreshCookieOptions(configuration);

        if (!TryGetPrincipal(context, out var userId, out var familyId))
        {
            return Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }
        if (await stateResolver.ResolveAsync(userId, familyId, cancellationToken) is null)
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session unavailable", "The authenticated session is no longer active.");
        }

        await SessionManagementRules.SignOutCurrentSessionAsync(userId, familyId, DateTimeOffset.UtcNow, workspace, cancellationToken);
        ClearRefreshCookies(context.Response, refreshCookieOptions);
        NoStore(context.Response);
        return Results.Ok(new SignOutSessionResponse("LoggedOut"));
    }

    private static async Task<IResult> ListSessions(
        HttpContext context,
        ISessionManagementWorkspace workspace,
        IActiveSessionStateResolver stateResolver,
        CancellationToken cancellationToken)
    {
        NoStore(context.Response);
        if (!TryGetPrincipal(context, out var userId, out var familyId))
        {
            return Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }
        var now = DateTimeOffset.UtcNow;
        if (await stateResolver.ResolveAsync(userId, familyId, cancellationToken) is null)
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session unavailable", "The authenticated session is no longer active.");
        }

        var sessions = await SessionManagementRules.ListCurrentUserSessionsAsync(userId, familyId, now, workspace, cancellationToken);
        NoStore(context.Response);
        return Results.Ok(new SessionListResponse(sessions.Select(session => new SessionInfoResponse(
            session.CreatedAt, session.LastActiveAt, session.IdleExpiresAt, session.FamilyExpiresAt, session.IsCurrent)).ToArray()));
    }

    private static async Task<IResult> RevokeOtherSessions(
        HttpContext context,
        ISessionManagementWorkspace workspace,
        IActiveSessionStateResolver stateResolver,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        NoStore(context.Response);
        if (HasRefreshCookie(context) && !IsBrowserRequestAllowed(context, configuration))
        {
            return Problem(StatusCodes.Status403Forbidden, "Browser request rejected", "The request origin or CSRF proof is not allowed.");
        }
        if (!TryGetPrincipal(context, out var userId, out var familyId))
        {
            return Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }
        var now = DateTimeOffset.UtcNow;
        if (await stateResolver.ResolveAsync(userId, familyId, cancellationToken) is null)
        {
            return Problem(StatusCodes.Status401Unauthorized, "Session unavailable", "The authenticated session is no longer active.");
        }

        var revokedCount = await SessionManagementRules.RevokeOtherSessionsAsync(userId, familyId, now, workspace, cancellationToken);
        NoStore(context.Response);
        return Results.Ok(new RevokeOtherSessionsResponse(revokedCount));
    }

    private static bool TryGetPrincipal(HttpContext context, out string userId, out string familyId)
    {
        userId = context.User.FindFirstValue("sub") ?? string.Empty;
        familyId = context.User.FindFirstValue("sid") ?? string.Empty;
        return context.User.Identity?.IsAuthenticated == true
            && !string.IsNullOrWhiteSpace(userId)
            && !string.IsNullOrWhiteSpace(familyId);
    }

    private static bool IsBrowserRequestAllowed(HttpContext context, IConfiguration configuration)
    {
        if (!IsAllowedBrowserOrigin(context, configuration))
        {
            return false;
        }

        var csrfCookie = context.Request.Cookies[CsrfCookieName];
        var csrfHeader = context.Request.Headers[CsrfHeader].ToString();
        return !string.IsNullOrEmpty(csrfCookie)
            && !string.IsNullOrEmpty(csrfHeader)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(csrfCookie), Encoding.UTF8.GetBytes(csrfHeader));
    }

    private static bool IsAllowedBrowserOrigin(HttpContext context, IConfiguration configuration)
    {
        var sessionOrigins = configuration.GetSection("BuildZync:Session:AllowedOrigins").Get<string[]>() ?? [];
        var envOrigins = (configuration["ALLOWED_ORIGINS"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var origin = context.Request.Headers.Origin.ToString().Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(origin))
        {
            return false;
        }

        if (sessionOrigins.Concat(envOrigins)
            .Select(allowed => allowed.Trim().TrimEnd('/'))
            .Any(allowed => string.Equals(allowed, origin, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var env = context.RequestServices.GetService<IHostEnvironment>();
        if (env?.IsDevelopment() == true && Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.IsLoopback;
        }

        return false;
    }

    private static bool HasRefreshCookie(HttpContext context) =>
        context.Request.Cookies.ContainsKey(StandardRefreshCookie)
        || context.Request.Cookies.ContainsKey(AdminRefreshCookie);

    internal static void ClearRefreshCookies(HttpResponse response, CookieOptions refreshCookieOptions)
    {
        foreach (var cookieName in new[] { StandardRefreshCookie, AdminRefreshCookie })
        {
            var options = new CookieOptions
            {
                HttpOnly = refreshCookieOptions.HttpOnly,
                Secure = refreshCookieOptions.Secure,
                SameSite = refreshCookieOptions.SameSite,
                Path = refreshCookieOptions.Path,
                Domain = refreshCookieOptions.Domain,
                IsEssential = refreshCookieOptions.IsEssential,
                Expires = DateTimeOffset.UnixEpoch
            };
            response.Cookies.Append(cookieName, string.Empty, options);
        }
    }

    internal static CookieOptions CreateRefreshCookieOptions(IConfiguration configuration)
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

    internal static void NoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
    }

    internal static IResult Problem(int status, string title, string detail) =>
        Results.Problem(statusCode: status, title: title, detail: detail, type: "about:blank");

    internal static IResult ProblemWithCode(int status, string title, string detail, string errorCode) =>
        Results.Problem(
            statusCode: status,
            title: title,
            detail: detail,
            type: "about:blank",
            extensions: new Dictionary<string, object?>
            {
                ["errorCode"] = errorCode,
                ["code"] = errorCode
            });
}
