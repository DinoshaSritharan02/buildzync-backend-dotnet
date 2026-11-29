using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-15 HTTP: document withdraw (M6-05), claim open-revision (M6-08),
/// remittance dispute/reconcile (M6-09), handover correction revision (M8-01).
/// </summary>
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Owner")]
public class ActiveProjectBatch15EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Document_Withdraw_Published_Revision()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var withdraw = await client.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.PublishedDocumentId}/withdraw",
            null);
        var body = await withdraw.Content.ReadAsStringAsync();
        Assert.True(withdraw.StatusCode == HttpStatusCode.OK, body);
        var receipt = JsonSerializer.Deserialize<DocumentMutationReceiptDto>(body, JsonOptions)!;
        Assert.Equal("Withdrawn", receipt.RevisionPublicationState);
        Assert.Equal("Withdrawn", receipt.OwnerPublicationStatus);
    }

    [Fact]
    public async Task Claim_Open_Revision_After_Owner_Reject()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var reject = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.SubmittedClaimId}/decision",
            new ClaimVersionedRequest(2, Decision: "Reject", RejectionReason: "Scope incomplete"));
        var rejectBody = await reject.Content.ReadAsStringAsync();
        Assert.True(reject.StatusCode == HttpStatusCode.OK, rejectBody);

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);
        var revise = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.SubmittedClaimId}/open-revision",
            new ClaimOpenRevisionRequest("CLM-SUB-01-R2"));
        var reviseBody = await revise.Content.ReadAsStringAsync();
        Assert.True(revise.StatusCode == HttpStatusCode.OK, reviseBody);
        var summary = JsonSerializer.Deserialize<ClaimSummaryDto>(reviseBody, JsonOptions)!;
        Assert.Equal("Draft", summary.Status);
        Assert.NotEqual(SyntheticClaimFixture.SubmittedClaimId, summary.ClaimId); // new revision id
    }

    [Fact]
    public async Task Remittance_Dispute_Pending_Proof()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var submit = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/bank-remittance",
            new BankRemittanceRequest(
                "REF-BATCH15-DISPUTE",
                "BankTransfer",
                "Commercial Bank",
                1_000_000_00L,
                new DateOnly(2026, 11, 24),
                "org/proj/slips/batch15-dispute.pdf"));
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        var pending = JsonSerializer.Deserialize<PaymentProofSummaryDto>(submitBody, JsonOptions)!;

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);
        var dispute = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/dispute-remittance",
            new DisputeRemittanceRequest(pending.PaymentRecordId, "Amount mismatch on slip"));
        var disputeBody = await dispute.Content.ReadAsStringAsync();
        Assert.True(dispute.StatusCode == HttpStatusCode.OK, disputeBody);
        Assert.Equal(
            "Disputed",
            JsonSerializer.Deserialize<PaymentProofSummaryDto>(disputeBody, JsonOptions)!.PmVerificationStatus);
    }

    [Fact]
    public async Task Remittance_Verify_Then_Reconcile()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var submit = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/bank-remittance",
            new BankRemittanceRequest(
                "REF-BATCH15-OK",
                "BankTransfer",
                "Commercial Bank",
                1_000_000_00L,
                new DateOnly(2026, 11, 25),
                "org/proj/slips/batch15-ok.pdf"));
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        var proof = JsonSerializer.Deserialize<PaymentProofSummaryDto>(submitBody, JsonOptions)!;

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);
        var verify = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/verify-remittance",
            new VerifyRemittanceRequest(proof.PaymentRecordId, 1_000_000_00L, "Cleared"));
        var verifyBody = await verify.Content.ReadAsStringAsync();
        Assert.True(verify.StatusCode == HttpStatusCode.OK, verifyBody);

        var premature = await pm.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/reconcile",
            null);
        // After verify, no PendingPm; received+allocation should cover claim total.
        var reconcileBody = await premature.Content.ReadAsStringAsync();
        Assert.True(premature.StatusCode == HttpStatusCode.OK, reconcileBody);
        Assert.Equal(
            "Reconciled",
            JsonSerializer.Deserialize<ClaimSummaryDto>(reconcileBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Handover_Open_Correction_After_Owner_Return()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var returned = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/handover/return",
            new HandoverReturnRequest("Missing warranty page"));
        var returnedBody = await returned.Content.ReadAsStringAsync();
        Assert.True(returned.StatusCode == HttpStatusCode.OK, returnedBody);

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);
        var correction = await pm.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/handover/{SyntheticHandoverFixture.SubmittedHandoverId}/open-correction",
            null);
        var correctionBody = await correction.Content.ReadAsStringAsync();
        Assert.True(correction.StatusCode == HttpStatusCode.OK, correctionBody);
        var package = JsonSerializer.Deserialize<HandoverPackageSummaryDto>(correctionBody, JsonOptions)!;
        Assert.Equal("Draft", package.Status);
        Assert.Equal(2, package.Version);
        Assert.NotEqual(SyntheticHandoverFixture.SubmittedHandoverId, package.HandoverId); // new package id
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
