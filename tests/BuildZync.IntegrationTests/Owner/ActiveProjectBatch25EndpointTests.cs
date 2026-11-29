using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-25 HTTP: document revisions/tech-review, owner revisions,
/// handover respond, variation breakdown, contract-adjustments, owner finance summary.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectBatch25EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly Guid AgreementId =
        Guid.Parse("a1111111-1111-4111-8111-111111111111");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Document_Revision_TechReview_And_Owner_Revision_List()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var revise = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}/revisions",
            new DocumentRevisionCreateRequest(
                "Rev-B",
                "org/proj/docs/fnd-rev-b.pdf",
                "application/pdf",
                13_500));
        var reviseBody = await revise.Content.ReadAsStringAsync();
        Assert.True(revise.StatusCode == HttpStatusCode.OK, reviseBody);
        var receipt = JsonSerializer.Deserialize<DocumentMutationReceiptDto>(reviseBody, JsonOptions)!;
        Assert.Equal("Rev-B", receipt.RevisionLabel);
        Assert.Equal("Draft", receipt.ReviewState);
        Assert.DoesNotContain("objectKey", reviseBody, StringComparison.OrdinalIgnoreCase);

        var tech = await pm.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}/tech-review",
            null);
        var techBody = await tech.Content.ReadAsStringAsync();
        Assert.True(tech.StatusCode == HttpStatusCode.OK, techBody);
        Assert.Equal(
            "Reviewed",
            JsonSerializer.Deserialize<DocumentMutationReceiptDto>(techBody, JsonOptions)!.ReviewState);

        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);
        var ownerRevs = await owner.GetAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.PublishedDocumentId}/revisions");
        var ownerBody = await ownerRevs.Content.ReadAsStringAsync();
        Assert.True(ownerRevs.StatusCode == HttpStatusCode.OK, ownerBody);
        var rows = JsonSerializer.Deserialize<List<OwnerDocumentRevisionDto>>(ownerBody, JsonOptions);
        Assert.NotNull(rows);
        Assert.Contains(rows!, r => r.RevisionId == SyntheticDocumentFixture.PublishedRevisionId);
        Assert.DoesNotContain("objectKey", ownerBody, StringComparison.OrdinalIgnoreCase);

        var internalHidden = await owner.GetAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}/revisions");
        Assert.Equal(HttpStatusCode.NotFound, internalHidden.StatusCode);
    }

    [Fact]
    public async Task Handover_Respond_Return_Then_Breakdown_Adjustments_Finance()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var respond = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/handover/{SyntheticHandoverFixture.SubmittedHandoverId}/respond",
            new HandoverRespondRequest("Return", "Missing O&M booklet"));
        var respondBody = await respond.Content.ReadAsStringAsync();
        Assert.True(respond.StatusCode == HttpStatusCode.OK, respondBody);
        Assert.Contains("Returned", respondBody, StringComparison.OrdinalIgnoreCase);

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var breakdown = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/breakdown");
        var breakdownBody = await breakdown.Content.ReadAsStringAsync();
        Assert.True(breakdown.StatusCode == HttpStatusCode.OK, breakdownBody);
        var bd = JsonSerializer.Deserialize<VariationBreakdownDto>(breakdownBody, JsonOptions)!;
        Assert.Equal(1_200_000_00L, bd.CostImpactMinorUnits);
        Assert.Contains(bd.Lines, l => l.LineCode == "WIN-ALU-01");

        var approve = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/approve",
            new VariationVersionedRequest(2, ExpectedProposalVersion: 1));
        var approveBody = await approve.Content.ReadAsStringAsync();
        Assert.True(approve.StatusCode == HttpStatusCode.OK, approveBody);

        var apply = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/apply-baseline",
            new VariationBaselineApplyRequest(AgreementId, ExpectedRowVersion: 3));
        var applyBody = await apply.Content.ReadAsStringAsync();
        Assert.True(apply.StatusCode == HttpStatusCode.OK, applyBody);

        var adjustments = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/contract-adjustments");
        var adjustmentsBody = await adjustments.Content.ReadAsStringAsync();
        Assert.True(adjustments.StatusCode == HttpStatusCode.OK, adjustmentsBody);
        var adj = JsonSerializer.Deserialize<List<ContractAdjustmentDto>>(adjustmentsBody, JsonOptions);
        Assert.NotNull(adj);
        Assert.Contains(
            adj!,
            a => a.SourceId == SyntheticVariationFixture.PendingReviewVariationId &&
                 a.AmountMinorUnits == 1_200_000_00L);

        var finance = await owner.GetAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/finance/summary");
        var financeBody = await finance.Content.ReadAsStringAsync();
        Assert.True(finance.StatusCode == HttpStatusCode.OK, financeBody);
        var summary = JsonSerializer.Deserialize<OwnerFinanceSummaryDto>(financeBody, JsonOptions)!;
        Assert.Equal(SyntheticFixtureIds.ProjectId, summary.ProjectId);
        Assert.True(summary.AdjustmentCount >= 1);
        Assert.Equal(1_200_000_00L, summary.AdjustmentTotalMinorUnits);
        Assert.True(summary.ClaimCount >= 1);
        Assert.DoesNotContain("objectKey", financeBody, StringComparison.OrdinalIgnoreCase);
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
