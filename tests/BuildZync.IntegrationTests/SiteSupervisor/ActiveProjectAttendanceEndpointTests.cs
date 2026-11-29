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
/// Batch-6 HTTP: Supervisor muster attest + role-scoped muster reads.
/// </summary>
[Trait("Stakeholder", "SiteSupervisor")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectAttendanceEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task ContractorMuster_Lists_Seeded_Attendance_For_Date()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster?date={SyntheticAttendanceFixture.SeedMusterDate:yyyy-MM-dd}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var rows = JsonSerializer.Deserialize<List<AttendanceRecordDto>>(body, JsonOptions);
        Assert.NotNull(rows);
        Assert.Single(rows!);
        Assert.Equal(SyntheticAttendanceFixture.MasonMemberId, rows[0].WorkforceMemberId);
        Assert.Equal("Kasun Perera", rows[0].MemberFullName);
        Assert.DoesNotContain("workerUserId", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("login", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Owner_Cannot_List_Contractor_Muster()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster?date={SyntheticAttendanceFixture.SeedMusterDate:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Supervisor_Records_Muster_Then_Sees_On_Today_When_Utc_Matches()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var record = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster",
            new AttendanceMusterRequest(
                SyntheticAttendanceFixture.CarpenterMemberId,
                today,
                "Day",
                IsPresent: true,
                HoursWorked: 8m));
        var recordBody = await record.Content.ReadAsStringAsync();
        Assert.True(record.StatusCode == HttpStatusCode.OK, recordBody);

        var dto = JsonSerializer.Deserialize<AttendanceRecordDto>(recordBody, JsonOptions)!;
        Assert.Equal(SyntheticAttendanceFixture.CarpenterMemberId, dto.WorkforceMemberId);
        Assert.True(dto.IsPresent);

        var todayList = await client.GetAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/attendance/today");
        var todayBody = await todayList.Content.ReadAsStringAsync();
        Assert.True(todayList.StatusCode == HttpStatusCode.OK, todayBody);
        Assert.Contains(SyntheticAttendanceFixture.CarpenterMemberId.ToString(), todayBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Duplicate_Muster_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster",
            new AttendanceMusterRequest(
                SyntheticAttendanceFixture.MasonMemberId,
                SyntheticAttendanceFixture.SeedMusterDate,
                "Day",
                IsPresent: true,
                HoursWorked: 8m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            "FIELD_DUPLICATE_ATTENDANCE",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inactive_Workforce_Member_Rejected()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster",
            new AttendanceMusterRequest(
                SyntheticAttendanceFixture.InactiveMemberId,
                new DateOnly(2026, 11, 24),
                "Day",
                IsPresent: true,
                HoursWorked: 8m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "FIELD_VALIDATION_FAILED",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unassigned_Supervisor_Cannot_Record_Muster()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.UnassignedSupervisorUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster",
            new AttendanceMusterRequest(
                SyntheticAttendanceFixture.CarpenterMemberId,
                new DateOnly(2026, 11, 24),
                "Day",
                IsPresent: true,
                HoursWorked: 8m));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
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
