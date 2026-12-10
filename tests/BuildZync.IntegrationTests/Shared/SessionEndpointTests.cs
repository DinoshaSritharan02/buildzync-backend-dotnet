using System.Net;
using System.Net.Http.Json;
using BuildZync.Api;
using BuildZync.Api.Endpoints.Identity;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public sealed class SessionEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static WebApplicationFactory<Program> CreateFactory(string? allowedOrigin = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseEnvironment("Development");
            if (!string.IsNullOrWhiteSpace(allowedOrigin))
            {
                builder.UseSetting("BuildZync:Session:AllowedOrigins:0", allowedOrigin);
            }
            builder.ConfigureLogging(logging => logging.ClearProviders());
        });

    [Fact]
    public async Task Protected_session_routes_reject_anonymous_requests()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var list = await client.GetAsync("/v1/me/sessions");
        var signOut = await client.PostAsync("/v1/auth/sign-out", content: null);
        var revokeOthers = await client.DeleteAsync("/v1/me/sessions");

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, signOut.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, revokeOthers.StatusCode);
    }

    [Fact]
    public async Task Refresh_validates_credential_source_and_never_consumes_while_production_gate_is_closed()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        const string syntheticRefresh = "synthetic_refresh_value_that_is_long_enough_for_shape_validation";

        using var mobile = await client.PostAsJsonAsync("/v1/auth/session/refresh", new RefreshSessionRequest(syntheticRefresh));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, mobile.StatusCode);
        Assert.Equal("no-store", mobile.Headers.CacheControl?.ToString());
        var responseBody = await mobile.Content.ReadAsStringAsync();
        Assert.DoesNotContain(syntheticRefresh, responseBody, StringComparison.Ordinal);

        using var conflictRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/session/refresh")
        {
            Content = JsonContent.Create(new RefreshSessionRequest(syntheticRefresh))
        };
        conflictRequest.Headers.TryAddWithoutValidation("Cookie", $"{SessionEndpoints.StandardRefreshCookie}=browser_refresh_value_that_is_long_enough; {SessionEndpoints.CsrfCookieName}=csrf-value");
        using var conflict = await client.SendAsync(conflictRequest);
        Assert.Equal(HttpStatusCode.BadRequest, conflict.StatusCode);
        Assert.Equal("no-store", conflict.Headers.CacheControl?.ToString());

        using var browserRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/session/refresh");
        browserRequest.Headers.TryAddWithoutValidation("Cookie", $"{SessionEndpoints.StandardRefreshCookie}=browser_refresh_value_that_is_long_enough; {SessionEndpoints.CsrfCookieName}=csrf-value");
        using var browser = await client.SendAsync(browserRequest);
        Assert.Equal(HttpStatusCode.Forbidden, browser.StatusCode);
        Assert.Equal("no-store", browser.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Csrf_bootstrap_is_origin_checked_and_returns_the_cookie_bound_proof()
    {
        const string allowedOrigin = "https://owner.example.test";
        await using var factory = CreateFactory(allowedOrigin);
        using var client = factory.CreateClient();

        using var bootstrapRequest = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/session/csrf");
        bootstrapRequest.Headers.TryAddWithoutValidation("Origin", allowedOrigin);
        using var bootstrap = await client.SendAsync(bootstrapRequest);

        Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
        Assert.Equal("no-store", bootstrap.Headers.CacheControl?.ToString());
        var bootstrapBody = await bootstrap.Content.ReadFromJsonAsync<CsrfBootstrapResponse>();
        Assert.NotNull(bootstrapBody);
        Assert.True(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(bootstrapBody.CsrfToken).Length >= 32);
        var csrfCookie = Assert.Single(bootstrap.Headers.GetValues("Set-Cookie"));
        Assert.Contains($"{SessionEndpoints.CsrfCookieName}=", csrfCookie, StringComparison.Ordinal);
        Assert.Contains("secure", csrfCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", csrfCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", csrfCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", csrfCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", csrfCookie, StringComparison.OrdinalIgnoreCase);

        using var rejectedOriginRequest = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/session/csrf");
        rejectedOriginRequest.Headers.TryAddWithoutValidation("Origin", "https://attacker.example.test");
        using var rejectedOrigin = await client.SendAsync(rejectedOriginRequest);
        Assert.Equal(HttpStatusCode.Forbidden, rejectedOrigin.StatusCode);
        Assert.False(rejectedOrigin.Headers.TryGetValues("Set-Cookie", out _));

        using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/session/refresh");
        refreshRequest.Headers.TryAddWithoutValidation("Origin", allowedOrigin);
        refreshRequest.Headers.TryAddWithoutValidation("X-CSRF-Token", bootstrapBody.CsrfToken);
        refreshRequest.Headers.TryAddWithoutValidation("Cookie", $"{SessionEndpoints.StandardRefreshCookie}=a_valid_shape_refresh_credential_1234567890; {SessionEndpoints.CsrfCookieName}={bootstrapBody.CsrfToken}");
        using var gatedRefresh = await client.SendAsync(refreshRequest);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, gatedRefresh.StatusCode);
        Assert.Equal("no-store", gatedRefresh.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Cookie_backed_sign_out_and_revoke_other_reject_unapproved_origin()
    {
        const string allowedOrigin = "https://owner.example.test";
        var workspace = new RecordingSessionWorkspace();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", allowedOrigin);
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "M102Test";
                    options.DefaultChallengeScheme = "M102Test";
                }).AddScheme<AuthenticationSchemeOptions, SessionTestAuthenticationHandler>("M102Test", _ => { });
                services.RemoveAll<ISessionManagementWorkspace>();
                services.AddSingleton<ISessionManagementWorkspace>(workspace);
                services.RemoveAll<IActiveSessionStateResolver>();
                services.AddSingleton<IActiveSessionStateResolver>(new ActiveSessionStateResolverStub());
            });
        });
        using var client = factory.CreateClient();
        var cookies = $"{SessionEndpoints.StandardRefreshCookie}=refresh_credential_value_long_enough; {SessionEndpoints.CsrfCookieName}=csrf_value";

        using var signOutRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/sign-out");
        signOutRequest.Headers.TryAddWithoutValidation("Origin", "https://attacker.example.test");
        signOutRequest.Headers.TryAddWithoutValidation("Cookie", cookies);
        signOutRequest.Headers.TryAddWithoutValidation("X-CSRF-Token", "csrf_value");
        using var signOut = await client.SendAsync(signOutRequest);
        Assert.Equal(HttpStatusCode.Forbidden, signOut.StatusCode);
        Assert.Equal("no-store", signOut.Headers.CacheControl?.ToString());

        using var revokeRequest = new HttpRequestMessage(HttpMethod.Delete, "/v1/me/sessions");
        revokeRequest.Headers.TryAddWithoutValidation("Origin", "https://attacker.example.test");
        revokeRequest.Headers.TryAddWithoutValidation("Cookie", cookies);
        revokeRequest.Headers.TryAddWithoutValidation("X-CSRF-Token", "csrf_value");
        using var revoke = await client.SendAsync(revokeRequest);
        Assert.Equal(HttpStatusCode.Forbidden, revoke.StatusCode);
        Assert.Equal("no-store", revoke.Headers.CacheControl?.ToString());
        Assert.Null(workspace.LastUserId);
    }

    [Fact]
    public async Task Authenticated_session_routes_derive_user_and_family_only_from_server_principal()
    {
        var workspace = new RecordingSessionWorkspace();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "M102Test";
                    options.DefaultChallengeScheme = "M102Test";
                }).AddScheme<AuthenticationSchemeOptions, SessionTestAuthenticationHandler>("M102Test", _ => { });
                services.RemoveAll<ISessionManagementWorkspace>();
                services.AddSingleton<ISessionManagementWorkspace>(workspace);
                services.RemoveAll<IActiveSessionStateResolver>();
                services.AddSingleton<IActiveSessionStateResolver>(new ActiveSessionStateResolverStub());
            });
        });
        using var client = factory.CreateClient();

        using var listed = await client.GetAsync("/v1/me/sessions?userId=usr_attacker");
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        var json = await listed.Content.ReadAsStringAsync();
        Assert.Contains("familyExpiresAt", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("usr_attacker", json, StringComparison.Ordinal);
        Assert.Equal("usr_authenticated", workspace.LastUserId);

        using var revoked = await client.DeleteAsync("/v1/me/sessions");
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.Equal("usr_authenticated", workspace.LastUserId);
        Assert.Equal("fam_current", workspace.LastFamilyId);

        using var signedOut = await client.PostAsync("/v1/auth/sign-out", content: null);
        Assert.Equal(HttpStatusCode.OK, signedOut.StatusCode);
        Assert.Equal("usr_authenticated", workspace.LastUserId);
        Assert.Equal("fam_current", workspace.LastFamilyId);
        Assert.Equal("no-store", signedOut.Headers.CacheControl?.ToString());
        var clearedCookies = signedOut.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Equal(2, clearedCookies.Length);
        Assert.Contains(clearedCookies, cookie => cookie.StartsWith($"{SessionEndpoints.StandardRefreshCookie}=", StringComparison.Ordinal));
        Assert.Contains(clearedCookies, cookie => cookie.StartsWith($"{SessionEndpoints.AdminRefreshCookie}=", StringComparison.Ordinal));
        Assert.All(clearedCookies, cookie =>
        {
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Repeated_sign_out_rejects_the_already_revoked_session()
    {
        var workspace = new RecordingSessionWorkspace();
        var resolver = new ActiveSessionStateResolverStub();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "M102Test";
                    options.DefaultChallengeScheme = "M102Test";
                }).AddScheme<AuthenticationSchemeOptions, SessionTestAuthenticationHandler>("M102Test", _ => { });
                services.RemoveAll<ISessionManagementWorkspace>();
                services.AddSingleton<ISessionManagementWorkspace>(workspace);
                services.RemoveAll<IActiveSessionStateResolver>();
                services.AddSingleton<IActiveSessionStateResolver>(resolver);
            });
        });
        using var client = factory.CreateClient();

        using var firstSignOut = await client.PostAsync("/v1/auth/sign-out", content: null);
        Assert.Equal(HttpStatusCode.OK, firstSignOut.StatusCode);
        Assert.Equal(1, workspace.CurrentFamilyRevocations);

        resolver.Active = false;
        using var repeatedSignOut = await client.PostAsync("/v1/auth/sign-out", content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, repeatedSignOut.StatusCode);
        Assert.Equal("no-store", repeatedSignOut.Headers.CacheControl?.ToString());
        Assert.Equal(1, workspace.CurrentFamilyRevocations);
    }

    private sealed class ActiveSessionStateResolverStub : IActiveSessionStateResolver
    {
        public bool Active { get; set; } = true;

        public ValueTask<ActiveSessionState?> ResolveAsync(string canonicalUserId, string sessionFamilyId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ActiveSessionState?>(Active && canonicalUserId == "usr_authenticated" && sessionFamilyId == "fam_current"
                ? new ActiveSessionState(AccountCategories.ProjectOwner)
                : null);
    }

    [Fact]
    public async Task Development_cors_allows_loopback_flutter_web_preflight_and_rejects_unapproved_remote_origin()
    {
        await using var factory = CreateFactory("https://owner.example.test");
        using var client = factory.CreateClient();

        using var flutterPreflight = new HttpRequestMessage(HttpMethod.Options, "/v1/auth/owner/register");
        flutterPreflight.Headers.TryAddWithoutValidation("Origin", "http://localhost:52341");
        flutterPreflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        flutterPreflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type");
        using var flutterResponse = await client.SendAsync(flutterPreflight);

        Assert.True(flutterResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedHeaders));
        Assert.Contains("http://localhost:52341", allowedHeaders);

        using var evilPreflight = new HttpRequestMessage(HttpMethod.Options, "/v1/auth/owner/register");
        evilPreflight.Headers.TryAddWithoutValidation("Origin", "https://attacker.example.test");
        evilPreflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        evilPreflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type");
        using var evilResponse = await client.SendAsync(evilPreflight);

        Assert.False(evilResponse.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Same_origin_csrf_bootstrap_allows_trusted_referer_or_sec_fetch_site_and_rejects_untrusted_referer()
    {
        const string allowedOrigin = "https://owner.example.test";
        await using var factory = CreateFactory(allowedOrigin);
        using var client = factory.CreateClient();

        using var refererReq = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/session/csrf");
        refererReq.Headers.TryAddWithoutValidation("Referer", "http://localhost:4200/contractor/dashboard");
        using var refererRes = await client.SendAsync(refererReq);
        Assert.Equal(HttpStatusCode.OK, refererRes.StatusCode);

        using var secFetchReq = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/session/csrf");
        secFetchReq.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
        using var secFetchRes = await client.SendAsync(secFetchReq);
        Assert.Equal(HttpStatusCode.OK, secFetchRes.StatusCode);

        using var badRefererReq = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/session/csrf");
        badRefererReq.Headers.TryAddWithoutValidation("Referer", "https://attacker.example.test/phish");
        using var badRefererRes = await client.SendAsync(badRefererReq);
        Assert.Equal(HttpStatusCode.Forbidden, badRefererRes.StatusCode);

        using var crossSiteReq = new HttpRequestMessage(HttpMethod.Get, "/v1/auth/session/csrf");
        crossSiteReq.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
        using var crossSiteRes = await client.SendAsync(crossSiteReq);
        Assert.Equal(HttpStatusCode.Forbidden, crossSiteRes.StatusCode);
    }

    [Fact]
    public async Task Refresh_and_sign_out_disambiguate_shared_localhost_cookies_via_portal_header()
    {
        const string allowedOrigin = "http://localhost:4200";
        var workspace = new RecordingSessionWorkspace();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting("BuildZync:Session:AllowedOrigins:0", allowedOrigin);
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = "M102Test";
                    options.DefaultChallengeScheme = "M102Test";
                }).AddScheme<AuthenticationSchemeOptions, SessionTestAuthenticationHandler>("M102Test", _ => { });
                services.RemoveAll<ISessionManagementWorkspace>();
                services.AddSingleton<ISessionManagementWorkspace>(workspace);
                services.RemoveAll<IActiveSessionStateResolver>();
                services.AddSingleton<IActiveSessionStateResolver>(new ActiveSessionStateResolverStub());
            });
        });
        using var client = factory.CreateClient();
        var bothCookies = $"{SessionEndpoints.StandardRefreshCookie}=standard_refresh_value_that_is_long_enough; {SessionEndpoints.AdminRefreshCookie}=admin_refresh_value_that_is_long_enough; {SessionEndpoints.CsrfCookieName}=csrf_value";

        // Without X-BuildZync-Portal, dual cookies remain ambiguous (400 Bad Request)
        using var ambiguousReq = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/session/refresh");
        ambiguousReq.Headers.TryAddWithoutValidation("Origin", allowedOrigin);
        ambiguousReq.Headers.TryAddWithoutValidation("Cookie", bothCookies);
        ambiguousReq.Headers.TryAddWithoutValidation("X-CSRF-Token", "csrf_value");
        using var ambiguousRes = await client.SendAsync(ambiguousReq);
        Assert.Equal(HttpStatusCode.BadRequest, ambiguousRes.StatusCode);

        // With X-BuildZync-Portal: Admin, disambiguates cleanly and advances past cookie-source validation
        using var adminReq = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/session/refresh");
        adminReq.Headers.TryAddWithoutValidation("Origin", allowedOrigin);
        adminReq.Headers.TryAddWithoutValidation("Cookie", bothCookies);
        adminReq.Headers.TryAddWithoutValidation("X-CSRF-Token", "csrf_value");
        adminReq.Headers.TryAddWithoutValidation("X-BuildZync-Portal", "Admin");
        using var adminRes = await client.SendAsync(adminReq);
        Assert.NotEqual(HttpStatusCode.BadRequest, adminRes.StatusCode);

        // Portal-scoped sign-out clears only that portal's cookie
        using var stdSignOutReq = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/sign-out");
        stdSignOutReq.Headers.TryAddWithoutValidation("Origin", allowedOrigin);
        stdSignOutReq.Headers.TryAddWithoutValidation("Cookie", bothCookies);
        stdSignOutReq.Headers.TryAddWithoutValidation("X-CSRF-Token", "csrf_value");
        stdSignOutReq.Headers.TryAddWithoutValidation("X-BuildZync-Portal", "Standard");
        using var stdSignOutRes = await client.SendAsync(stdSignOutReq);
        Assert.Equal(HttpStatusCode.OK, stdSignOutRes.StatusCode);
        var clearedCookie = Assert.Single(stdSignOutRes.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith($"{SessionEndpoints.StandardRefreshCookie}=", clearedCookie, StringComparison.Ordinal);
    }

    private sealed class RecordingSessionWorkspace : ISessionManagementWorkspace
    {
        public string? LastUserId { get; private set; }
        public string? LastFamilyId { get; private set; }
        public int CurrentFamilyRevocations { get; private set; }

        public Task<IReadOnlyList<AuthSession>> GetActiveSessionsForUserAsync(string canonicalUserId, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            LastUserId = canonicalUserId;
            IReadOnlyList<AuthSession> sessions =
            [
                new AuthSession
                {
                    Id = "session-test-row",
                    UserId = canonicalUserId,
                    RefreshTokenHash = new string('a', 64),
                    FamilyId = "fam_current",
                    CreatedAt = now.AddMinutes(-5),
                    ExpiresAt = now.AddDays(7),
                    FamilyExpiresAt = now.AddDays(30)
                }
            ];
            return Task.FromResult(sessions);
        }

        public Task<int> RevokeOtherActiveFamiliesAsync(string canonicalUserId, string currentFamilyId, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            LastUserId = canonicalUserId;
            LastFamilyId = currentFamilyId;
            return Task.FromResult(2);
        }

        public Task<int> RevokeCurrentFamilyAsync(string canonicalUserId, string currentFamilyId, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            LastUserId = canonicalUserId;
            LastFamilyId = currentFamilyId;
            CurrentFamilyRevocations++;
            return Task.FromResult(1);
        }
    }

    private sealed class SessionTestAuthenticationHandler(
        Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new[]
            {
                new Claim("sub", "usr_authenticated"),
                new Claim("sid", "fam_current")
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
