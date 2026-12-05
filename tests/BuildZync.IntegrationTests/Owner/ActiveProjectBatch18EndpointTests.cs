using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-18 HTTP: claim lines + begin-review; daily begin-review + open-correction.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "SiteSupervisor")]
public class ActiveProjectBatch18EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly Guid FreshLineSourceId =
        Guid.Parse("a1a1a1a1-a1a1-4a1a-8a1a-a1a1a1a1a1a1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Claim_Add_Line_Then_Owner_Begin_Review()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var add = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.DraftClaimId}/lines",
            new ClaimEligibleLineRequest(
                "Unforeseen",
                FreshLineSourceId,
                "Unforeseen",
                250_000_00L,
                "Site contingency"));
        var addBody = await add.Content.ReadAsStringAsync();
        Assert.True(add.StatusCode == HttpStatusCode.OK, addBody);
        var draft = JsonSerializer.Deserialize<ClaimSummaryDto>(addBody, JsonOptions)!;
        Assert.Equal("Draft", draft.Status);
        Assert.Equal("25000000", draft.UnforeseenAmount.AmountMinorUnits);

        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);
        var begin = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.SubmittedClaimId}/begin-review",
            new ClaimVersionedRequest(2));
        var beginBody = await begin.Content.ReadAsStringAsync();
        Assert.True(begin.StatusCode == HttpStatusCode.OK, beginBody);
        Assert.Equal(
            "OwnerReview",
            JsonSerializer.Deserialize<OwnerClaimDecisionDto>(beginBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Daily_Begin_Review_Then_Return_Open_Correction()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var begin = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/begin-review",
            new DailyReportVersionedRequest(1));
        var beginBody = await begin.Content.ReadAsStringAsync();
        Assert.True(begin.StatusCode == HttpStatusCode.OK, beginBody);
        var underReview = JsonSerializer.Deserialize<DailyReportReviewReceiptDto>(beginBody, JsonOptions)!;
        Assert.Equal("UnderReview", underReview.Status);
        Assert.Equal("BeginReview", underReview.EventType);

        var returned = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/return",
            new DailyReportReturnRequest(underReview.RowVersion, "Need more weather detail"));
        var returnedBody = await returned.Content.ReadAsStringAsync();
        Assert.True(returned.StatusCode == HttpStatusCode.OK, returnedBody);
        Assert.Equal(
            "Returned",
            JsonSerializer.Deserialize<DailyReportReviewReceiptDto>(returnedBody, JsonOptions)!.Status);

        using var supervisor = CreateClient(factory);
        AddActor(supervisor, SyntheticFixtureIds.SupervisorUserId);
        var correction = await supervisor.PostAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/open-correction",
            null);
        var correctionBody = await correction.Content.ReadAsStringAsync();
        Assert.True(correction.StatusCode == HttpStatusCode.OK, correctionBody);
        var draft = JsonSerializer.Deserialize<DailyReportReviewReceiptDto>(correctionBody, JsonOptions)!;
        Assert.Equal("Draft", draft.Status);
        Assert.NotEqual(SyntheticDailyReportFixture.SubmittedReportId, draft.ReportId);
    }

    private static void AddActor(HttpClient client, Guid userId) =>
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            userId.ToString());

    private static WebApplicationFactory<Program> CreateFixtureHost() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "true");
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
}
