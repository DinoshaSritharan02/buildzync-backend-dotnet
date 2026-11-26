using System.Net;
using System.Reflection;
using System.Security.Claims;
using BuildZync.Api.Authentication;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BuildZync.IntegrationTests;

public sealed class M2SessionFailClosedTests
{
    [Fact]
    public void Prepared_live_bearer_cases_stay_not_run()
    {
        Assert.Equal(7, M2LiveBearerReadiness.PreparedCases.Count);
        Assert.All(M2LiveBearerReadiness.PreparedCases, prepared => Assert.Equal(M2LiveBearerReadiness.NotRun, prepared.Status));
        Assert.Contains(M2LiveBearerReadiness.PreparedCases, prepared => prepared.Id == "foreign-owner-denial");
        Assert.Contains(M2LiveBearerReadiness.PreparedCases, prepared => prepared.Id == "non-member-contractor-denial");
        Assert.Contains(M2LiveBearerReadiness.PreparedCases, prepared => prepared.Id == "client-organisation-claim-ignored");

        var live = typeof(M2ApprovedHandlerHostTests).GetMethod(
            "Live_bearer_denies_a_foreign_owner_and_a_non_member_contractor",
            BindingFlags.Instance | BindingFlags.Public);
        var skip = live!.GetCustomAttribute<FactAttribute>()!.Skip;
        Assert.Contains(M2LiveBearerReadiness.NotRun, skip, StringComparison.Ordinal);
        Assert.False(SessionProductionGate.IssuanceApproved);
        Assert.False(M2ApprovedEndpointMap.MountedOnHost);
        Assert.False(M2CoreEndpoints.RoutesPublished);
    }

    [Fact]
    public async Task Unavailable_handler_rejects_an_anonymous_protected_request()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication("BuildZyncUnavailable")
            .AddScheme<AuthenticationSchemeOptions, UnavailableSessionAuthenticationHandler>("BuildZyncUnavailable", _ => { });
        builder.Services.AddAuthorization();

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/protected", () => Results.Text("protected-body")).RequireAuthorization();
        await app.StartAsync();

        var response = await app.GetTestClient().GetAsync("/protected");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("protected-body", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await app.StopAsync();
    }

    [Fact]
    public void Program_fails_startup_when_only_the_issuer_is_configured()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("BuildZync:Session:Issuer", "https://issuer.example.test/buildzync");
        });

        var failure = StartupFailure(() => factory.CreateClient());
        Assert.Contains("configured together", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Program_fails_startup_when_only_thumbprints_are_configured()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("BuildZync:Session:Issuer", "");
            builder.UseSetting("BuildZync:Session:SigningCertificateThumbprints:0", "NOT_A_CERTIFICATE");
        });

        var failure = StartupFailure(() => factory.CreateClient());
        Assert.Contains("configured together", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("NOT_A_CERTIFICATE", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Checked_in_host_selects_unavailable_authentication_and_leaves_m2_unmapped()
    {
        var program = SourceFile("src", "BuildZync.Api", "Program.cs");
        var absentBranch = program.IndexOf("AddAuthentication(\"BuildZyncUnavailable\")", StringComparison.Ordinal);
        var partialGuard = program.IndexOf("must be configured together", StringComparison.Ordinal);
        Assert.True(absentBranch > 0);
        Assert.True(partialGuard > absentBranch);
        Assert.DoesNotContain("MapApprovedM2Handlers", program, StringComparison.Ordinal);
        Assert.DoesNotContain("MapM2CoreEndpoints", program, StringComparison.Ordinal);

        var map = SourceFile("src", "BuildZync.Api", "Endpoints", "Tender", "M2ApprovedEndpointMap.cs");
        Assert.Contains("MountedOnHost = false", map, StringComparison.Ordinal);
        Assert.Equal(6, CountOf(map, ".RequireAuthorization()"));
        var directory = map.IndexOf("MapGet(\"/v1/public/contractors\"", StringComparison.Ordinal);
        var nextRoute = map.IndexOf("MapGet(", directory + 1, StringComparison.Ordinal);
        var directoryStatement = map[directory..nextRoute];
        Assert.DoesNotContain("RequireAuthorization", directoryStatement, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Anonymous_session_and_a_client_org_claim_do_not_supply_an_organisation()
    {
        var anonymous = new DefaultHttpContext();
        var missing = await M2SessionActor.ResolveAsync(anonymous, CancellationToken.None);
        Assert.False(missing.Authenticated);
        Assert.Null(missing.Actor);

        var forged = new DefaultHttpContext();
        forged.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "usr_pm"),
            new Claim("sid", "family_1"),
            new Claim("org", "org_forged")
        ], authenticationType: "Bearer"));
        forged.RequestServices = new OrgResolverServices();
        var actor = await M2SessionActor.ResolveAsync(forged, CancellationToken.None);
        Assert.True(actor.Authenticated);
        Assert.Equal("usr_pm", actor.Actor!.UserId);
        Assert.Null(actor.Actor.OrganisationId);
        Assert.False(M2ActorRules.TrustActorOrganisationId);
    }

    private static InvalidOperationException StartupFailure(Action start)
    {
        try
        {
            start();
        }
        catch (Exception exception)
        {
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                if (current is InvalidOperationException invalid
                    && invalid.Message.Contains("configured together", StringComparison.Ordinal))
                {
                    return invalid;
                }
            }

            throw;
        }

        throw new InvalidOperationException("The host started with a partial session configuration.");
    }

    private static string SourceFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Required source file was not found.");
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private sealed class OrgResolverServices : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IActiveSessionStateResolver)
                ? new OrgResolver()
                : null;
    }

    private sealed class OrgResolver : IActiveSessionStateResolver
    {
        public ValueTask<ActiveSessionState?> ResolveAsync(
            string canonicalUserId,
            string sessionFamilyId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ActiveSessionState?>(new ActiveSessionState(AccountCategories.ContractorPm));
    }
}
