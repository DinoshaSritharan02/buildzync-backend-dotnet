using System.Net;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts;
using BuildZync.Domain.Common;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Governance")]
[Trait("Stakeholder", "Admin")]
public class M0SharedContractEvidenceTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    [Fact]
    public async Task Synthetic_fixture_denies_a_different_organisation_for_the_same_pm_user()
    {
        var otherOrganisation = ActiveProjectSyntheticFixture.ContractorPm() with
        {
            OrganisationId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb")
        };

        var snapshot = await new FakeActiveProjectReadClient().GetSnapshotAsync(
            SyntheticFixtureIds.ProjectId,
            otherOrganisation);

        Assert.Null(snapshot);
        Assert.Equal(typeof(Guid), typeof(ActorContext).GetProperty(nameof(ActorContext.UserId))!.PropertyType);
        Assert.Equal(typeof(string), typeof(BuildZync.Application.Identity.ActorContext).GetProperty("UserId")!.PropertyType);
        Assert.Null(typeof(ActorContext).GetProperty("AccountStatus"));
        Assert.Null(typeof(MoneyWire).GetProperty("Currency"));
        Assert.NotNull(typeof(BuildZync.Contracts.Common.MoneyAmountDto).GetProperty("Currency"));
    }

    [Fact]
    public async Task Anonymous_production_admin_skeleton_returns_metadata_without_a_session()
    {
        await using var production = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
        });
        using var client = production.CreateClient();

        var modules = await client.GetAsync("/v1/admin/modules");
        var users = await client.GetAsync("/v1/admin/users");
        var modulesBody = await modules.Content.ReadAsStringAsync();
        var usersBody = await users.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, modules.StatusCode);
        Assert.Contains("LIVE_DB_BACKED", modulesBody, StringComparison.Ordinal);
        Assert.DoesNotContain("accessToken", modulesBody, StringComparison.OrdinalIgnoreCase);
        // Operational Admin routes require synthetic MFA fixtures or Dev1 session â€” anonymous Production is 401.
        Assert.Equal(HttpStatusCode.Unauthorized, users.StatusCode);
        Assert.DoesNotContain("accessToken", usersBody, StringComparison.OrdinalIgnoreCase);
    }
}
