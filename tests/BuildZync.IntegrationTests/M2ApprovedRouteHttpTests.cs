using System.Net;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Proves the approved M2 routes are not published while the M1 session bearer is unmounted.
/// The connection points at a closed local port and is not a protected database.
/// </summary>
public sealed class M2ApprovedRouteHttpTests
{
    private const string ClosedPortConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    [Fact]
    public async Task Approved_routes_return_not_found_until_the_session_bearer_is_mounted()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ClosedPortConnection);
        });
        using var client = factory.CreateClient();

        foreach (var (method, path) in new (string Method, string Path)[]
        {
            ("POST", "/v1/owner/projects"),
            ("GET", "/v1/owner/projects/prj_1"),
            ("PATCH", "/v1/owner/projects/prj_1"),
            ("GET", "/v1/public/contractors"),
            ("GET", "/v1/owner/projects/prj_1/tenders/rnd_1/bids-comparison"),
            ("POST", "/v1/contractor/tenders/tin_1/decline"),
            ("POST", "/v1/contractor/tenders/tin_1/accept")
        })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
