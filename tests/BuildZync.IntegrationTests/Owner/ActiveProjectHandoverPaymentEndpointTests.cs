using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-9 HTTP: handover publish/accept + remittance proof â‰  PM receipt.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectHandoverPaymentEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Owner_List_Handover_Shows_Submitted_Only_Without_ObjectKeys()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/handover");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var items = JsonSerializer.Deserialize<List<OwnerPublishedHandoverDto>>(body, JsonOptions);
        Assert.NotNull(items);
        // Submitted + AcceptedCompleted are Owner-visible; Draft is not.
        Assert.Equal(2, items!.Count);
        Assert.Contains(items, i => i.HandoverId == SyntheticHandoverFixture.SubmittedHandoverId);
        Assert.Contains(items, i => i.HandoverId == SyntheticHandoverFixture.AcceptedHandoverId);
        Assert.DoesNotContain("objectKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("org/proj/handover", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Assemble_Checklist_And_Documents_Then_Publish()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var create = await client.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/handover", null);
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var draft = JsonSerializer.Deserialize<HandoverPackageSummaryDto>(createBody, JsonOptions)!;
        Assert.Equal("Draft", draft.Status);

        foreach (var code in new[] { "KEYS", "WARRANTY_PACK", "AS_BUILT", "COMPLETION_CERT" })
        {
            var checklist = await client.PostAsJsonAsync(
                $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/handover/{draft.HandoverId}/checklist/complete",
                new HandoverChecklistCompleteRequest(code));
            Assert.True(checklist.StatusCode == HttpStatusCode.OK, await checklist.Content.ReadAsStringAsync());
        }

        var attachCompletion = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/handover/{draft.HandoverId}/documents",
            new HandoverAttachDocumentRequest(
                "CompletionCertificate",
                "org/proj/handover/new-completion.pdf",
                "application/pdf",
                8_000));
        Assert.Equal(HttpStatusCode.OK, attachCompletion.StatusCode);

        var attachWarranty = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/handover/{draft.HandoverId}/documents",
            new HandoverAttachDocumentRequest(
                "WarrantyPack",
                "org/proj/handover/new-warranty.pdf",
                "application/pdf",
                7_000));
        Assert.Equal(HttpStatusCode.OK, attachWarranty.StatusCode);

        var publish = await client.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/handover/{draft.HandoverId}/publish",
            null);
        var publishBody = await publish.Content.ReadAsStringAsync();
        Assert.True(publish.StatusCode == HttpStatusCode.OK, publishBody);
        Assert.Equal(
            "SubmittedToOwner",
            JsonSerializer.Deserialize<HandoverPackageSummaryDto>(publishBody, JsonOptions)!.Status);
        Assert.DoesNotContain("objectKey", publishBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Owner_Return_Requires_Reason()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/handover/return",
            new HandoverReturnRequest(" "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "HND_RETURN_REASON_REQUIRED",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_Without_Documents_Returns409_UploadNotPublish()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/handover/{SyntheticHandoverFixture.DraftHandoverId}/publish",
            null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            "HND_UPLOAD_NOT_PUBLISH",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Owner_Accept_Seed_Submitted_Package()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var accept = await client.PostAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/handover/accept", null);
        var body = await accept.Content.ReadAsStringAsync();
        Assert.True(accept.StatusCode == HttpStatusCode.OK, body);
        Assert.Equal(
            "AcceptedCompleted",
            JsonSerializer.Deserialize<OwnerPublishedHandoverDto>(body, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Remittance_Proof_Then_Pm_Verify_Receipt()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var submit = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/bank-remittance",
            new BankRemittanceRequest(
                "REF-2026-001",
                "BankTransfer",
                "Commercial Bank",
                1_000_000_00L,
                new DateOnly(2026, 11, 24),
                "org/proj/slips/ref-2026-001.pdf"));
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        var proof = JsonSerializer.Deserialize<PaymentProofSummaryDto>(submitBody, JsonOptions)!;
        Assert.Equal("PendingPm", proof.PmVerificationStatus);
        Assert.Null(proof.AmountReceived);
        Assert.DoesNotContain("objectKey", submitBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("org/proj/slips", submitBody, StringComparison.OrdinalIgnoreCase);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var list = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/remittance");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        Assert.Contains(proof.PaymentRecordId.ToString(), listBody, StringComparison.OrdinalIgnoreCase);

        var verify = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/verify-remittance",
            new VerifyRemittanceRequest(proof.PaymentRecordId, 1_000_000_00L, "Funds cleared"));
        var verifyBody = await verify.Content.ReadAsStringAsync();
        Assert.True(verify.StatusCode == HttpStatusCode.OK, verifyBody);
        var verified = JsonSerializer.Deserialize<PaymentProofSummaryDto>(verifyBody, JsonOptions)!;
        Assert.Equal("VerifiedReceived", verified.PmVerificationStatus);
        Assert.NotNull(verified.AmountReceived);
        Assert.NotNull(verified.VerifiedAt);
    }

    [Fact]
    public async Task Duplicate_Payment_Ref_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var first = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/bank-remittance",
            new BankRemittanceRequest(
                "REF-DUP",
                "BankTransfer",
                "HNB",
                500_000_00L,
                new DateOnly(2026, 11, 24),
                "org/proj/slips/dup.pdf"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/bank-remittance",
            new BankRemittanceRequest(
                "REF-DUP",
                "BankTransfer",
                "HNB",
                500_000_00L,
                new DateOnly(2026, 11, 24),
                "org/proj/slips/dup-2.pdf"));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains(
            "FIN_DUPLICATE_PAYMENT_REF",
            await second.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Public_Slip_Url_Rejected()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/bank-remittance",
            new BankRemittanceRequest(
                "REF-URL",
                "BankTransfer",
                "BOC",
                100_000_00L,
                new DateOnly(2026, 11, 24),
                "https://cdn.example.com/slip.pdf"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "FIN_PUBLIC_URL_FORBIDDEN",
            await response.Content.ReadAsStringAsync(),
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
