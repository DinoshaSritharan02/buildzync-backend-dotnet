using System.Net;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Api.OpenApi;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

public sealed class BuildZyncOpenApiTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly string[] DisallowedRawClassTags =
    [
        "BuildZync.Api",
        "ApprovedTenderHandlers",
        "TenderCoreEndpoints",
        "ContractorAuthEndpoints",
        "GoogleAuthEndpoints",
        "SessionEndpoints",
        "OwnerWorkspaceEndpoints",
        "AgreementLifecycleEndpoints",
        "ContractorCompanyEndpoints",
        "ContractorOperationsEndpoints",
        "AdminPlatformDirectoryEndpoints",
        "AdminVerificationAndAuditEndpoints"
    ];

    private static WebApplicationFactory<Program> CreateFactory(string environment) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
        });

    [Fact]
    public async Task Development_exposes_swagger_ui_and_valid_openapi_v1_document_with_bearer_scheme()
    {
        await using var factory = CreateFactory("Development");
        using var client = factory.CreateClient();

        var uiResponse = await client.GetAsync("/swagger/index.html");
        var initJsResponse = await client.GetAsync("/swagger/index.js");
        var openApiResponse = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, uiResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, initJsResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);

        var initJs = await initJsResponse.Content.ReadAsStringAsync();
        Assert.Contains("/openapi/v1.json", initJs, StringComparison.Ordinal);
        Assert.Contains("\"persistAuthorization\":true", initJs, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        Assert.Equal("BuildZync Platform API", root.GetProperty("info").GetProperty("title").GetString());

        var bearer = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
        Assert.Equal("JWT", bearer.GetProperty("bearerFormat").GetString());
    }

    [Fact]
    public async Task Production_does_not_expose_swagger_or_openapi()
    {
        await using var factory = CreateFactory("Production");
        using var client = factory.CreateClient();

        var uiResponse = await client.GetAsync("/swagger/index.html");
        var openApiResponse = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.NotFound, uiResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, openApiResponse.StatusCode);
    }

    [Fact]
    public async Task OpenApi_document_groups_endpoints_cleanly_with_summaries_and_security_requirements()
    {
        await using var factory = CreateFactory("Development");
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = doc.RootElement.GetProperty("paths");

        var operationCount = 0;
        foreach (var pathEntry in paths.EnumerateObject())
        {
            foreach (var methodEntry in pathEntry.Value.EnumerateObject())
            {
                if (methodEntry.Name is not ("get" or "post" or "put" or "patch" or "delete"))
                {
                    continue;
                }

                operationCount++;
                var op = methodEntry.Value;
                var summary = op.TryGetProperty("summary", out var summaryEl) ? summaryEl.GetString() : null;
                Assert.False(string.IsNullOrWhiteSpace(summary), $"Missing summary for {methodEntry.Name.ToUpperInvariant()} {pathEntry.Name}");

                Assert.True(op.TryGetProperty("tags", out var tagsEl) && tagsEl.GetArrayLength() > 0,
                    $"Missing tags for {methodEntry.Name.ToUpperInvariant()} {pathEntry.Name}");

                foreach (var tagEl in tagsEl.EnumerateArray())
                {
                    var tag = tagEl.GetString()!;
                    Assert.DoesNotContain(tag, DisallowedRawClassTags);
                }
            }
        }

        Assert.True(operationCount >= 360, $"Expected >= 360 operations, found {operationCount}.");

        // Public endpoints must not require Bearer
        var publicContractorsGet = paths.GetProperty("/v1/public/contractors").GetProperty("get");
        Assert.Contains("Contractor Discovery", publicContractorsGet.GetProperty("tags").EnumerateArray().Select(e => e.GetString()));
        Assert.False(HasBearerSecurity(publicContractorsGet));

        var healthGet = paths.GetProperty("/health").GetProperty("get");
        Assert.Contains("Platform Health", healthGet.GetProperty("tags").EnumerateArray().Select(e => e.GetString()));
        Assert.False(HasBearerSecurity(healthGet));

        var signInPost = paths.GetProperty("/v1/auth/sign-in").GetProperty("post");
        Assert.False(HasBearerSecurity(signInPost));

        // Protected endpoints (both attribute-based and manual TenderSessionActor/AdminGovernanceHttp) must require Bearer
        var protectedRoutes = new (string Path, string Method)[]
        {
            ("/v1/me", "get"),
            ("/v1/owner/projects", "post"),
            ("/v1/owner/projects/{projectId}/workspace", "get"),
            ("/v1/contractor/dashboard", "get"),
            ("/v1/contractor/company", "get"),
            ("/v1/agreements/{agreementId}", "get"),
            ("/v1/supervisor/projects/{projectId}/operations", "get"),
            ("/v1/admin/verification-submissions", "get")
        };

        foreach (var (path, method) in protectedRoutes)
        {
            var op = paths.GetProperty(path).GetProperty(method);
            Assert.True(HasBearerSecurity(op), $"Expected Bearer security requirement on {method.ToUpperInvariant()} {path}");
            Assert.True(op.GetProperty("responses").TryGetProperty("401", out _),
                $"Expected 401 response documented on {method.ToUpperInvariant()} {path}");
        }
    }

    private static bool HasBearerSecurity(JsonElement operation)
    {
        if (!operation.TryGetProperty("security", out var secEl))
        {
            return false;
        }

        foreach (var req in secEl.EnumerateArray())
        {
            if (req.TryGetProperty(BuildZyncOpenApiExtensions.BearerSchemeId, out _))
            {
                return true;
            }
        }

        return false;
    }
}
