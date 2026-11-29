using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Regression tests verifying zero duplicate route collisions across Program.cs endpoints,
/// healthy OpenAPI document generation, and unified GUID/string route dispatch.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class RouteIntegrityTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly Regex ParameterSegmentRegex = new(@"\{[^}]+\}", RegexOptions.Compiled);

    [Fact]
    public void Live_Host_Has_Zero_Duplicate_Method_And_Normalized_Path_Collisions()
    {
        using var factory = CreateHost(enableSyntheticFixtures: false);
        var endpointDataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        var registeredRoutes = endpointDataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var rawPattern = endpoint.RoutePattern.RawText ?? string.Empty;
                if (!rawPattern.StartsWith("/v1", StringComparison.OrdinalIgnoreCase) &&
                    !rawPattern.StartsWith("/health", StringComparison.OrdinalIgnoreCase))
                {
                    return Array.Empty<(string Key, string RawPattern)>();
                }

                var normalized = "/" + ParameterSegmentRegex
                    .Replace(rawPattern.Trim(), "{id}")
                    .Trim('/');

                var methods = endpoint.Metadata
                    .OfType<HttpMethodMetadata>()
                    .SelectMany(m => m.HttpMethods)
                    .DefaultIfEmpty("ANY")
                    .Distinct(StringComparer.OrdinalIgnoreCase);

                return methods.Select(method => (Key: $"{method.ToUpperInvariant()} {normalized}", RawPattern: rawPattern));
            })
            .ToList();

        Assert.NotEmpty(registeredRoutes);

        var duplicates = registeredRoutes
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} ({string.Join(" vs ", g.Select(item => item.RawPattern))})")
            .ToList();

        Assert.True(duplicates.Count == 0, $"Duplicate routes found: {string.Join("; ", duplicates)}");
    }

    [Fact]
    public async Task Previously_Colliding_And_Overlapped_Routes_Fail_Closed_With_401_Not_500()
    {
        await using var factory = CreateHost(enableSyntheticFixtures: false);
        using var client = factory.CreateClient();

        var sampleGuid = Guid.NewGuid().ToString("D");
        var probeCases = new (HttpMethod Method, string Path)[]
        {
            (HttpMethod.Get, "/v1/owner/projects"),
            (HttpMethod.Get, "/v1/contractor/tenders"),
            (HttpMethod.Get, "/v1/contractor/tenders/inv_1"),
            (HttpMethod.Post, "/v1/contractor/quotations/qtn_1/submit"),
            (HttpMethod.Get, $"/v1/admin/users/{sampleGuid}"),
            (HttpMethod.Get, "/v1/admin/users/usr_1"),
            (HttpMethod.Post, $"/v1/admin/users/{sampleGuid}/restrict"),
            (HttpMethod.Post, "/v1/admin/users/usr_1/restrict"),
            (HttpMethod.Post, $"/v1/admin/users/{sampleGuid}/reactivate"),
            (HttpMethod.Post, "/v1/admin/users/usr_1/reactivate"),
            (HttpMethod.Get, $"/v1/admin/projects/{sampleGuid}"),
            (HttpMethod.Get, "/v1/admin/projects/prj_1"),
            (HttpMethod.Post, $"/v1/admin/announcements/{sampleGuid}/publish"),
            (HttpMethod.Post, "/v1/admin/announcements/ann_1/publish"),
            (HttpMethod.Get, $"/v1/admin/announcements/{sampleGuid}/delivery"),
            (HttpMethod.Get, "/v1/admin/announcements/ann_1/delivery"),
            (HttpMethod.Post, $"/v1/contractor/projects/{sampleGuid}/claims"),
            (HttpMethod.Post, "/v1/contractor/projects/prj_1/claims"),
            (HttpMethod.Post, $"/v1/contractor/projects/{sampleGuid}/variations"),
            (HttpMethod.Post, "/v1/contractor/projects/prj_1/variations"),
            (HttpMethod.Post, $"/v1/supervisor/projects/{sampleGuid}/daily-reports"),
            (HttpMethod.Post, "/v1/supervisor/projects/prj_1/daily-reports"),
            (HttpMethod.Get, $"/v1/projects/{sampleGuid}/daily-reports/{sampleGuid}"),
            (HttpMethod.Get, $"/v1/projects/{sampleGuid}/daily-reports/2026-11-28"),
        };

        foreach (var (method, path) in probeCases)
        {
            using var request = new HttpRequestMessage(method, path);
            var response = await client.SendAsync(request);
            Assert.True(
                response.StatusCode == HttpStatusCode.Unauthorized,
                $"Expected 401 for {method} {path}, got {(int)response.StatusCode} {response.StatusCode}.");
        }
    }

    [Fact]
    public async Task Development_OpenApi_Includes_Consolidated_Routes()
    {
        await using var factory = CreateHost(enableSyntheticFixtures: false);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var openApiJson = await response.Content.ReadAsStringAsync();
        Assert.Contains("/v1/owner/projects", openApiJson, StringComparison.Ordinal);
        Assert.Contains("/v1/contractor/tenders", openApiJson, StringComparison.Ordinal);
        Assert.Contains("/v1/admin/users/{userId}", openApiJson, StringComparison.Ordinal);
        Assert.Contains("/v1/projects/{projectId}/daily-reports/{reportIdOrDate}", openApiJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unified_DailyReport_Lookup_And_Malformed_Json_Validation_Work_Under_FixtureHost()
    {
        await using var factory = CreateHost(enableSyntheticFixtures: true);
        using var supervisorClient = factory.CreateClient();
        supervisorClient.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.SupervisorUserId.ToString("D"));

        var byId = await supervisorClient.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.PublishedReportId}");
        Assert.Equal(HttpStatusCode.OK, byId.StatusCode);

        var byDate = await supervisorClient.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedDate:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, byDate.StatusCode);

        var invalidParam = await supervisorClient.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/not-a-date-or-guid");
        Assert.Equal(HttpStatusCode.BadRequest, invalidParam.StatusCode);

        using var pmClient = factory.CreateClient();
        pmClient.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.ContractorPmUserId.ToString("D"));

        using var malformedBody = new StringContent("{bad", Encoding.UTF8, "application/json");
        var badClaim = await pmClient.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims",
            malformedBody);
        Assert.Equal(HttpStatusCode.BadRequest, badClaim.StatusCode);
    }

    private static WebApplicationFactory<Program> CreateHost(bool enableSyntheticFixtures) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting(
                SyntheticFixtureEnvironment.EnableConfigKey,
                enableSyntheticFixtures ? "true" : "false");
        });
}
