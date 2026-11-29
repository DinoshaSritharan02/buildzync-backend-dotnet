using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-6 HTTP: Supervisor daily-report draft â†’ update â†’ submit (before PM review).
/// </summary>
[Trait("Stakeholder", "SiteSupervisor")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectDailyReportAuthoringEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly DateOnly FreshDraftDate = new(2026, 11, 23);

    [Fact]
    public async Task Draft_Update_Submit_Then_Pm_Can_Approve()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var draft = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/drafts",
            new DailyReportDraftRequest(FreshDraftDate, "SunnyClear"));
        var draftBody = await draft.Content.ReadAsStringAsync();
        Assert.True(draft.StatusCode == HttpStatusCode.OK, draftBody);
        var created = JsonSerializer.Deserialize<DailyReportDetailDto>(draftBody, JsonOptions)!;
        Assert.Equal("Draft", created.Status);
        Assert.Equal(FreshDraftDate, created.ReportDate);

        var update = await client.SendAsync(new HttpRequestMessage(
            HttpMethod.Patch,
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{created.ReportId}")
        {
            Content = JsonContent.Create(new DailyReportUpdateRequest(
                "Slab curing + formwork strip",
                LabourHeadcount: 6,
                WeatherCondition: "PartlyCloudy"))
        });
        var updateBody = await update.Content.ReadAsStringAsync();
        Assert.True(update.StatusCode == HttpStatusCode.OK, updateBody);
        var updated = JsonSerializer.Deserialize<DailyReportDetailDto>(updateBody, JsonOptions)!;
        Assert.Equal(6, updated.LabourHeadcount);
        Assert.Equal("Slab curing + formwork strip", updated.SummaryOfWork);

        var submit = await client.PostAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{created.ReportId}/submit",
            null);
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        Assert.Equal(
            "Submitted",
            JsonSerializer.Deserialize<DailyReportDetailDto>(submitBody, JsonOptions)!.Status);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);
        var approve = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{created.ReportId}/approve",
            new DailyReportVersionedRequest(2));
        var approveBody = await approve.Content.ReadAsStringAsync();
        Assert.True(approve.StatusCode == HttpStatusCode.OK, approveBody);
        Assert.Equal(
            "Reviewed",
            JsonSerializer.Deserialize<DailyReportReviewReceiptDto>(approveBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Duplicate_Draft_Date_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/drafts",
            new DailyReportDraftRequest(SyntheticDailyReportFixture.SubmittedDate, "SunnyClear"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Submit_Empty_Summary_Returns400()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var draft = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/drafts",
            new DailyReportDraftRequest(new DateOnly(2026, 11, 24), "SunnyClear"));
        var created = JsonSerializer.Deserialize<DailyReportDetailDto>(
            await draft.Content.ReadAsStringAsync(), JsonOptions)!;

        var submit = await client.PostAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{created.ReportId}/submit",
            null);
        Assert.Equal(HttpStatusCode.BadRequest, submit.StatusCode);
        Assert.Contains(
            "FIELD_VALIDATION_FAILED",
            await submit.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pm_Cannot_Create_Draft()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/drafts",
            new DailyReportDraftRequest(new DateOnly(2026, 11, 25), "SunnyClear"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Submit_With_Muster_Headcount_Mismatch_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        // Seed muster already has 1 present on SeedMusterDate â€” report for that date exists as Submitted.
        // Create draft on a new date, record one present, then set labour_headcount wrong.
        var date = new DateOnly(2026, 11, 26);
        var draft = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/drafts",
            new DailyReportDraftRequest(date, "PartlyCloudy"));
        var created = JsonSerializer.Deserialize<DailyReportDetailDto>(
            await draft.Content.ReadAsStringAsync(), JsonOptions)!;

        var muster = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster",
            new AttendanceMusterRequest(
                SyntheticAttendanceFixture.CarpenterMemberId,
                date,
                "Day",
                IsPresent: true,
                HoursWorked: 8m));
        Assert.Equal(HttpStatusCode.OK, muster.StatusCode);

        var update = await client.SendAsync(new HttpRequestMessage(
            HttpMethod.Patch,
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{created.ReportId}")
        {
            Content = JsonContent.Create(new DailyReportUpdateRequest(
                "Mismatch headcount day",
                LabourHeadcount: 99))
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var submit = await client.PostAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{created.ReportId}/submit",
            null);
        Assert.Equal(HttpStatusCode.Conflict, submit.StatusCode);
        Assert.Contains(
            "FIELD_HEADCOUNT_MISMATCH",
            await submit.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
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
