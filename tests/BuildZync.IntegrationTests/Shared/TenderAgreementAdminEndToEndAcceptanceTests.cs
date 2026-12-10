using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Application.Features.AgreementLifecycle;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.AgreementLifecycle;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.AgreementLifecycle;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Live authenticated HTTP + PostgreSQL acceptance tests covering Identity, Tender, Agreement,
/// Contractor Company Profile, AI Vault, Verification, and Admin Governance flows.
/// Opt-in via BUILDZYNC_DEV1_TEST_CONNECTION_STRING targeting disposable database 'buildzync_migration_test'.
/// Never touches buildzync_dev or buildzync_m0_fresh_test.
/// </summary>
[Trait("Stakeholder", "Shared")]
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Admin")]
public sealed class TenderAgreementAdminEndToEndAcceptanceTests : IDisposable
{
    public const string EnvVarName = "BUILDZYNC_DEV1_TEST_CONNECTION_STRING";
    public const string ApprovalVariable = "BUILDZYNC_DEV1_TEST_APPROVED_DATABASE";
    public const string ProposedResetDatabaseName = "buildzync_m811_reset_e2e_20261129";

    /// <summary>
    /// Authorized dedicated disposable reset database provisioned for M8-11 acceptance.
    /// Never allows resetting buildzync_dev, buildzync_migration_test, or M0-04/M8-05 DBs.
    /// </summary>
    public static readonly string? AuthorizedDatabaseName = ProposedResetDatabaseName;

    internal static PostgresTargetRule CreateTargetRule(string? authorizedDatabase = null)
    {
        var db = authorizedDatabase ?? AuthorizedDatabaseName;
        IReadOnlyCollection<string> approved = string.IsNullOrWhiteSpace(db) ? [] : [db];
        return new PostgresTargetRule("M8-11 Reset E2E", approved, RequireApprovalMatch: true);
    }

    internal static NpgsqlConnectionStringBuilder ValidateAuthorizedResetTarget(
        string? rawConnection,
        string? approvalValue,
        string? authorizedDatabase = null,
        Func<string, string?>? readEnv = null) =>
        PostgresTestTargetGuard.RequireApprovedTarget(
            CreateTargetRule(authorizedDatabase),
            rawConnection,
            approvalValue,
            readEnv);

    internal static void EnsureSafeCatalogForReset(
        IEnumerable<(string Category, string Identity)> objects,
        IReadOnlySet<string> expectedEfTables)
    {
        foreach (var (category, identity) in objects)
        {
            if (category == "extension" && identity == "plpgsql")
            {
                continue;
            }

            if (category == "table" && (identity == "__EFMigrationsHistory" || expectedEfTables.Contains(identity)))
            {
                continue;
            }

            throw new InvalidOperationException(
                $"Reset refused: unexpected database object ({category}:{identity}) found. Preserve target for manual review.");
        }
    }
    private const string GoogleIssuer = "https://accounts.google.com";
    private const string OwnerAud = "dev1-e2e-owner-flutter.apps.googleusercontent.com";
    private const string ContractorAud = "dev1-e2e-contractor-angular.apps.googleusercontent.com";
    private const string SessionIssuer = "https://dev1-e2e.buildzync.test";

    private readonly RSA _googleRsa = RSA.Create(2048);

    public void Dispose() => _googleRsa.Dispose();

    [Dev1ResetE2eFact]
    public async Task Live_M1_Onboarding_M2_Tender_M3_Activation_And_Outbox_EndToEnd()
    {
        var connectionString = RequireAuthorizedResetConnectionString();

        await ResetAndMigrateDatabaseAsync(connectionString);

        var mfaCaptures = new CapturingAdminMfaDispatcher();
        await using var factory = CreateLiveFactory(connectionString, mfaCaptures);
        using var client = factory.CreateClient();

        // Seed verified Contractors A & B + unverified Contractor C + foreign Owner F directly in DB
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var now = DateTimeOffset.UtcNow;
            SeedContractorFirm(db, "usr_pm_a", "pm_a@apex.test", "org_a", "Apex Builders", "BRN-A-1001", "Verified", now);
            SeedContractorFirm(db, "usr_pm_b", "pm_b@zenith.test", "org_b", "Zenith Constructors", "BRN-B-1002", "Verified", now);
            SeedContractorFirm(db, "usr_pm_c", "pm_c@unverified.test", "org_c", "Unverified Co", "BRN-C-1003", "PendingReview", now);
            db.Users.Add(new User
            {
                Id = "usr_owner_foreign",
                FullName = "Foreign Owner",
                Email = "foreign@owner.test",
                Phone = "+94770009999",
                PasswordHash = new Pbkdf2ContractorPasswordHasher().HashPassword("ForeignPass#2026!"),
                AccountCategory = AccountCategories.ProjectOwner,
                AccountState = AccountStates.Active,
                RegisteredAt = now,
                TokenVersion = 1
            });
            await db.SaveChangesAsync();
        }

        // 1. M1 Google OIDC Attempt + Exchange + Atomic Onboarding Ticket Redemption + Replay Defense
        var attemptResp = await client.PostAsJsonAsync("/v1/auth/google/attempts", new GoogleAttemptRequest("FlutterOwner", "OWNER"));
        Assert.Equal(HttpStatusCode.Created, attemptResp.StatusCode);
        var attempt = await attemptResp.Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        Assert.NotNull(attempt);

        var tNow = DateTimeOffset.UtcNow;
        var ownerSub = "google-sub-owner-" + Guid.NewGuid().ToString("N");
        var ownerEmail = $"owner.{Guid.NewGuid():N}@buildzync.test";
        var idToken = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa, GoogleIssuer, OwnerAud, ownerSub, attempt.Nonce, ownerEmail, tNow.AddSeconds(-5), tNow.AddMinutes(10));

        var exchangeResp = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(attempt.AttemptId, attempt.State, "FlutterOwner", new GoogleProofDto(IdToken: idToken)));
        Assert.Equal(HttpStatusCode.OK, exchangeResp.StatusCode);
        var exchangeBody = await exchangeResp.Content.ReadFromJsonAsync<GoogleExchangeResult>();
        Assert.NotNull(exchangeBody);
        Assert.Equal("OnboardingRequired", exchangeBody.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(exchangeBody.OnboardingTicket));

        var onboardResp = await client.PostAsJsonAsync("/v1/auth/google/onboarding/complete", new
        {
            onboardingTicket = exchangeBody.OnboardingTicket,
            userCategory = "OWNER",
            consentVersion = "v1",
            phone = "+94771112233",
            profile = new { fullName = "Owner One", email = ownerEmail, phoneNumber = "+94771112233" }
        });
        Assert.Equal(HttpStatusCode.OK, onboardResp.StatusCode);
        var onboardJson = await onboardResp.Content.ReadFromJsonAsync<JsonElement>();
        var onboardSession = onboardJson.TryGetProperty("session", out var nestedSession) ? nestedSession : onboardJson;
        var ownerToken = onboardSession.GetProperty("accessToken").GetString()!;
        var ownerRefresh = onboardSession.GetProperty("refreshToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(ownerToken));

        // Replay of consumed onboarding ticket must fail
        var replayOnboard = await client.PostAsJsonAsync("/v1/auth/google/onboarding/complete", new
        {
            onboardingTicket = exchangeBody.OnboardingTicket,
            userCategory = "OWNER",
            profile = new { fullName = "Owner One", email = ownerEmail, phone = "+94771112233" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, replayOnboard.StatusCode);

        // /v1/me returns server-resolved profile; anonymous fails 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/me")).StatusCode);
        using (var meReq = Authed(HttpMethod.Get, "/v1/me", ownerToken))
        {
            var meResp = await client.SendAsync(meReq);
            Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
            var meBody = await meResp.Content.ReadFromJsonAsync<JsonElement>();
            var resolvedRole = meBody.TryGetProperty("role", out var roleProp)
                ? roleProp.GetString()
                : meBody.GetProperty("accountCategory").GetString();
            Assert.Equal(AccountCategories.ProjectOwner, resolvedRole);
        }

        // Refresh rotation succeeds once and replay of old refresh token returns 401
        var refresh1 = await client.PostAsJsonAsync("/v1/auth/session/refresh", new { refreshToken = ownerRefresh });
        Assert.Equal(HttpStatusCode.OK, refresh1.StatusCode);
        var refreshReplay = await client.PostAsJsonAsync("/v1/auth/session/refresh", new { refreshToken = ownerRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshReplay.StatusCode);

        // Re-sign in via Google ExistingAccount (tests real JWT session issuance on Google Exchange)
        var attempt2 = await (await client.PostAsJsonAsync("/v1/auth/google/attempts", new GoogleAttemptRequest("FlutterOwner", "OWNER")))
            .Content.ReadFromJsonAsync<GoogleAttemptReceipt>();
        var idToken2 = GoogleIdTokenFixtureSigner.CreateToken(
            _googleRsa, GoogleIssuer, OwnerAud, ownerSub, attempt2!.Nonce, ownerEmail, tNow.AddSeconds(-5), tNow.AddMinutes(10));
        var exchange2 = await client.PostAsJsonAsync("/v1/auth/google/exchange",
            new GoogleExchangeRequest(attempt2.AttemptId, attempt2.State, "FlutterOwner", new GoogleProofDto(IdToken: idToken2)));
        Assert.Equal(HttpStatusCode.OK, exchange2.StatusCode);
        var exchange2Json = await exchange2.Content.ReadFromJsonAsync<JsonElement>();
        ownerToken = exchange2Json.GetProperty("session").GetProperty("accessToken").GetString()!;

        // Sign in Foreign Owner + PM A + PM B + PM C via credentials
        var foreignOwnerToken = await SignInPasswordAsync(client, "foreign@owner.test", "ForeignPass#2026!");
        var pmAToken = await SignInPasswordAsync(client, "pm_a@apex.test", "ContractorPass#2026!");
        var pmBToken = await SignInPasswordAsync(client, "pm_b@zenith.test", "ContractorPass#2026!");
        var pmCToken = await SignInPasswordAsync(client, "pm_c@unverified.test", "ContractorPass#2026!");

        // 2. M2-01 Owner Drafts, ETag, Attachments & Foreign Isolation
        var createProjectResp = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/owner/projects", ownerToken, new
        {
            title = "Hilltop Residence",
            district = "Colombo",
            location = "Nawala",
            projectType = "Residential"
        });
        Assert.Equal(HttpStatusCode.Created, createProjectResp.StatusCode);
        var createdProject = await createProjectResp.Content.ReadFromJsonAsync<OwnerProjectDetail>();
        Assert.NotNull(createdProject);
        var projectId = createdProject.ProjectId;
        var etag1 = createProjectResp.Headers.ETag!.Tag;
        Assert.Equal("\"1\"", etag1);

        // Foreign owner denied
        var foreignRead = await client.SendAsync(Authed(HttpMethod.Get, $"/v1/owner/projects/{projectId}", foreignOwnerToken));
        Assert.Equal(HttpStatusCode.NotFound, foreignRead.StatusCode);

        // Stale ETag rejected 412; valid ETag updates 200
        var stalePatch = AuthedJson(HttpMethod.Patch, $"/v1/owner/projects/{projectId}", ownerToken, new { title = "Stale Edit", district = "Colombo", location = "Nawala", projectType = "Residential" });
        stalePatch.Headers.TryAddWithoutValidation("If-Match", "\"99\"");
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await client.SendAsync(stalePatch)).StatusCode);

        var validPatch = AuthedJson(HttpMethod.Patch, $"/v1/owner/projects/{projectId}", ownerToken, new { title = "Hilltop Residence Updated", district = "Colombo", location = "Nawala", projectType = "Residential" });
        validPatch.Headers.TryAddWithoutValidation("If-Match", etag1);
        var patchResp = await client.SendAsync(validPatch);
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
        Assert.Equal("\"2\"", patchResp.Headers.ETag!.Tag);

        // Attach scope document
        var attachResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/attachments", ownerToken, new
        {
            fileName = "architectural-brief.pdf",
            mimeType = "application/pdf",
            fileSizeBytes = 4096
        });
        Assert.Equal(HttpStatusCode.Created, attachResp.StatusCode);

        // 3. M2-02 Discovery, Saved Contractors & 1 vs 2-3 Firm Rules
        var dirResp = await client.GetFromJsonAsync<ContractorDirectoryResponse>("/v1/public/contractors");
        Assert.NotNull(dirResp);
        Assert.DoesNotContain(dirResp.Items, c => c.OrganisationId == "org_c");
        Assert.Contains(dirResp.Items, c => c.OrganisationId == "org_a");
        Assert.Contains(dirResp.Items, c => c.OrganisationId == "org_b");

        var saveResp = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/owner/saved-contractors", ownerToken, new { organisationId = "org_a" });
        Assert.Equal(HttpStatusCode.Created, saveResp.StatusCode);

        // Unverified org C rejected
        var badInviteResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders", ownerToken, new
        {
            mode = "DirectQuotation",
            contractorOrgIds = new[] { "org_c" },
            submissionDeadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Conflict, badInviteResp.StatusCode);

        // Competitive with 1 firm rejected; valid Competitive with 2 firms succeeds
        var oneFirmComp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders", ownerToken, new
        {
            mode = "Competitive",
            contractorOrgIds = new[] { "org_a" },
            submissionDeadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.BadRequest, oneFirmComp.StatusCode);

        var tenderResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders", ownerToken, new
        {
            mode = "Competitive",
            contractorOrgIds = new[] { "org_a", "org_b" },
            submissionDeadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Created, tenderResp.StatusCode);
        var roundReceipt = await tenderResp.Content.ReadFromJsonAsync<TenderRoundReceipt>();
        Assert.NotNull(roundReceipt);
        Assert.Equal(2, roundReceipt.Invitations.Count);
        var invA = roundReceipt.Invitations.Single(i => i.OrganisationId == "org_a");
        var invB = roundReceipt.Invitations.Single(i => i.OrganisationId == "org_b");

        // 4. M2-03 Uninvited denial, Accept (empty body), Decline, Shared Tender File & Addendum
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Authed(HttpMethod.Get, $"/v1/contractor/tenders/{invA.InvitationId}", pmCToken))).StatusCode);

        // Decline with reasonCode rejected; valid decline succeeds
        var badDecline = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/tenders/{invB.InvitationId}/decline", pmBToken, new { explanation = "Busy", reasonCode = "CAPACITY" });
        Assert.Equal(HttpStatusCode.BadRequest, badDecline.StatusCode);
        var goodDecline = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/tenders/{invB.InvitationId}/decline", pmBToken, new { explanation = "Full capacity" });
        Assert.Equal(HttpStatusCode.OK, goodDecline.StatusCode);

        // Accept with empty body succeeds
        var acceptA = await client.SendAsync(Authed(HttpMethod.Post, $"/v1/contractor/tenders/{invA.InvitationId}/accept", pmAToken));
        Assert.Equal(HttpStatusCode.OK, acceptA.StatusCode);

        // Shared doc visible to PM A, hidden from PM B & C
        var tenderADetail = await (await client.SendAsync(Authed(HttpMethod.Get, $"/v1/contractor/tenders/{invA.InvitationId}", pmAToken)))
            .Content.ReadFromJsonAsync<JsonElement>();
        var sharedDocId = tenderADetail.GetProperty("documents")[0].GetProperty("documentId").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authed(HttpMethod.Get, $"/v1/contractor/tenders/{invA.InvitationId}/documents/{sharedDocId}", pmAToken))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Authed(HttpMethod.Get, $"/v1/contractor/tenders/{invA.InvitationId}/documents/{sharedDocId}", pmBToken))).StatusCode);

        // 5. M2-04 & M2-05 Quotations Create -> Edit -> Submit (Immutable) -> Revise -> Compare & Clarifications
        var quoteCreateResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/tenders/{invA.InvitationId}/quotes", pmAToken, new
        {
            proposedDurationMonths = 10,
            paymentTermsText = "Milestone 20/30/30/20",
            validityDays = 60,
            proposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(21)).ToString("yyyy-MM-dd"),
            estimatedCompletionDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(321)).ToString("yyyy-MM-dd"),
            boqLines = new object[]
            {
                new { itemCode = "01", description = "Excavation", unit = "m3", quantity = "10", rateMinorUnits = "150000", amountMinorUnits = "1500000", isOptional = false, sortOrder = 1 },
                new { itemCode = "02", description = "Provisional Sum", unit = "sum", quantity = "1", rateMinorUnits = (string?)null, amountMinorUnits = (string?)null, isOptional = true, sortOrder = 2 }
            }
        });
        Assert.Equal(HttpStatusCode.Created, quoteCreateResp.StatusCode);
        var q1 = await quoteCreateResp.Content.ReadFromJsonAsync<QuotationDetail>();
        Assert.NotNull(q1);
        Assert.Equal(1, q1.VersionNo);
        Assert.Null(q1.Lines[1].AmountMinorUnits); // Unpriced NULL preserved, NOT 0!

        // Owner cannot see Draft quote
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Authed(HttpMethod.Get, $"/v1/owner/quotations/{q1.QuotationId}", ownerToken))).StatusCode);

        // Submit v1
        var submit1Req = Authed(HttpMethod.Post, $"/v1/contractor/quotations/{q1.QuotationId}/submit", pmAToken);
        submit1Req.Headers.TryAddWithoutValidation("If-Match", q1.ETag);
        var submit1Resp = await client.SendAsync(submit1Req);
        Assert.Equal(HttpStatusCode.OK, submit1Resp.StatusCode);

        // Submitted v1 is immutable
        var editAfterSubmit = AuthedJson(HttpMethod.Patch, $"/v1/contractor/quotations/{q1.QuotationId}", pmAToken, new
        {
            proposedDurationMonths = 9,
            paymentTermsText = "Mutate",
            validityDays = 30,
            proposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(21)).ToString("yyyy-MM-dd"),
            estimatedCompletionDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(291)).ToString("yyyy-MM-dd"),
            boqLines = new object[] { new { itemCode = "01", description = "Excavation", unit = "m3", quantity = "10", rateMinorUnits = "100000", amountMinorUnits = "1000000", isOptional = false, sortOrder = 1 } }
        });
        editAfterSubmit.Headers.TryAddWithoutValidation("If-Match", submit1Resp.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(editAfterSubmit)).StatusCode);

        // Revise to v2 & submit v2
        var reviseQuoteResp = await client.SendAsync(Authed(HttpMethod.Post, $"/v1/contractor/quotations/{q1.QuotationId}/revisions", pmAToken));
        Assert.Equal(HttpStatusCode.Created, reviseQuoteResp.StatusCode);
        var q2Draft = await reviseQuoteResp.Content.ReadFromJsonAsync<QuotationDetail>();
        Assert.Equal(2, q2Draft!.VersionNo);

        var submit2Req = Authed(HttpMethod.Post, $"/v1/contractor/quotations/{q2Draft.QuotationId}/submit", pmAToken);
        submit2Req.Headers.TryAddWithoutValidation("If-Match", q2Draft.ETag);
        var submit2Resp = await client.SendAsync(submit2Req);
        Assert.Equal(HttpStatusCode.OK, submit2Resp.StatusCode);

        // Owner sees v2 in bids comparison; competing Contractor B cannot see Contractor A's quote
        var compResp = await client.SendAsync(Authed(HttpMethod.Get, $"/v1/owner/projects/{projectId}/tenders/{roundReceipt.TenderRoundId}/bids-comparison", ownerToken));
        Assert.Equal(HttpStatusCode.OK, compResp.StatusCode);
        var compBody = await compResp.Content.ReadFromJsonAsync<BidsComparisonResponse>();
        Assert.Contains(compBody!.Bids, b => b.QuotationId == q2Draft.QuotationId && b.SelectionReady);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Authed(HttpMethod.Get, $"/v1/quotations/{q2Draft.QuotationId}/boq-lines", pmBToken))).StatusCode);

        // 6. M2-12 Vault Tenant Isolation
        var ingestA = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/contractor/ai-vault/ingest", pmAToken, new { fileAssetId = "ast_vault_org_a", documentTitle = "Apex Secret Rate Card", docType = "PastBOQ", mimeType = "application/pdf" });
        Assert.Equal(HttpStatusCode.Created, ingestA.StatusCode);
        var queryB = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/contractor/ai-vault/query", pmBToken, new { question = "Apex Secret Rate Card" });
        Assert.Equal(HttpStatusCode.OK, queryB.StatusCode);
        var queryBJson = await queryB.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, queryBJson.GetProperty("citations").GetArrayLength());

        // 7. M3-01..M3-03, M3-06..M3-09 Selection -> Revise -> Stale Reject -> Dual Confirm -> Active + Outbox
        // Wrong version 99 rejected 412; exact v2 succeeds 201 and keeps Project non-active
        var badSelect = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders/{roundReceipt.TenderRoundId}/quotes/{q2Draft.QuotationId}/select", ownerToken, new { quotationVersion = 99 });
        Assert.Equal(HttpStatusCode.PreconditionFailed, badSelect.StatusCode);

        var goodSelect = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders/{roundReceipt.TenderRoundId}/quotes/{q2Draft.QuotationId}/select", ownerToken, new { quotationVersion = 2, agreedContractSumMinorUnits = 1500000L });
        Assert.Equal(HttpStatusCode.Created, goodSelect.StatusCode);
        var agr1 = await goodSelect.Content.ReadFromJsonAsync<JsonElement>();
        var agreementId = agr1.GetProperty("agreementId").GetString()!;
        Assert.False(agr1.GetProperty("isProjectActivated").GetBoolean());
        Assert.False(agr1.GetProperty("legalSignatureApproved").GetBoolean());

        // One-sided Owner confirmation does NOT activate project
        var ownerSign1 = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/agreements/{agreementId}/sign", ownerToken, new { expectedVersion = 1, expectedFingerprint = agr1.GetProperty("fingerprint").GetString() });
        Assert.Equal(HttpStatusCode.OK, ownerSign1.StatusCode);
        Assert.False((await ownerSign1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isProjectActivated").GetBoolean());

        // Revise to v2 clears owner confirmation; stale v1 Contractor confirmation rejected 412
        var reviseAgrResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/agreements/{agreementId}/revise", ownerToken, new { agreedContractSumMinorUnits = 1650000L });
        Assert.Equal(HttpStatusCode.OK, reviseAgrResp.StatusCode);
        var agr2 = await reviseAgrResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, agr2.GetProperty("version").GetInt32());
        Assert.False(agr2.GetProperty("ownerConfirmed").GetBoolean());

        var staleContractorSign = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/agreements/{agreementId}/sign", pmAToken, new { expectedVersion = 1 });
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleContractorSign.StatusCode);

        // AI 06 agreement explanation respects exact version
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/agreements/{agreementId}/ai/explain", ownerToken, new { expectedVersion = 1 })).StatusCode);
        var aiExplain2 = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/agreements/{agreementId}/ai/explain", ownerToken, new { expectedVersion = 2 });
        Assert.Equal(HttpStatusCode.OK, aiExplain2.StatusCode);

        // Mutual same-version confirmation on v2 atomically activates the same project + outbox + audit
        var fp2 = agr2.GetProperty("fingerprint").GetString();
        var ownerSign2 = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/agreements/{agreementId}/sign", ownerToken, new { expectedVersion = 2, expectedFingerprint = fp2 });
        Assert.Equal(HttpStatusCode.OK, ownerSign2.StatusCode);

        var pmSign2 = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/agreements/{agreementId}/sign", pmAToken, new { expectedVersion = 2, expectedFingerprint = fp2 });
        Assert.Equal(HttpStatusCode.OK, pmSign2.StatusCode);
        var activatedPayload = await pmSign2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(activatedPayload.GetProperty("isProjectActivated").GetBoolean());
        Assert.Equal("platform-confirmation", activatedPayload.GetProperty("confirmationAction").GetString());
        Assert.False(activatedPayload.GetProperty("legalSignatureApproved").GetBoolean());
        var outboxEventId = activatedPayload.GetProperty("activationEvent").GetProperty("eventId").GetString()!;

        // Replay confirmation on v2 must be idempotent and never create duplicate outbox rows
        var replaySign2 = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/agreements/{agreementId}/sign", pmAToken, new { expectedVersion = 2, expectedFingerprint = fp2 });
        Assert.Equal(HttpStatusCode.OK, replaySign2.StatusCode);

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var proj = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId);
            Assert.Equal("Active", proj.Status);
            Assert.Equal(1650000L, proj.ApprovedContractMinorUnits);

            var outboxRows = await db.Set<ProjectActivationOutboxEvent>().AsNoTracking().Where(e => e.ProjectId == projectId).ToListAsync();
            Assert.Single(outboxRows);
            Assert.Equal(outboxEventId, outboxRows[0].EventId);
            Assert.DoesNotContain("boqLines", outboxRows[0].PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain("email", outboxRows[0].PayloadJson, StringComparison.Ordinal);

            // M3-08 idempotent outbox consumer delivery check
            var lifecycle = verifyScope.ServiceProvider.GetRequiredService<EfAgreementLifecycleService>();
            var c1 = await lifecycle.TryConsumeActivationEventAsync(outboxEventId);
            var c2 = await lifecycle.TryConsumeActivationEventAsync(outboxEventId);
            Assert.True(c1.Accepted && !c1.AlreadyConsumed);
            Assert.True(c2.Accepted && c2.AlreadyConsumed);
        }
    }

    [Dev1ResetE2eFact]
    public async Task Live_M3_Transaction_Rollback_Leaves_Project_Draft_And_Outbox_Empty()
    {
        var connectionString = RequireAuthorizedResetConnectionString();

        await ResetAndMigrateDatabaseAsync(connectionString);

        var throwingHook = new ThrowingActivationHook();
        await using var factory = CreateLiveFactory(connectionString, new CapturingAdminMfaDispatcher(), throwingHook);
        using var client = factory.CreateClient();

        string projectId;
        string agreementId;
        string fp;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.Users.Add(new User
            {
                Id = "usr_rb_owner",
                FullName = "Rollback Owner",
                Email = "rb_owner@test.lk",
                Phone = "+94771000001",
                PasswordHash = new Pbkdf2ContractorPasswordHasher().HashPassword("RbOwner#2026!"),
                AccountCategory = AccountCategories.ProjectOwner,
                AccountState = AccountStates.Active,
                RegisteredAt = now,
                TokenVersion = 1
            });
            SeedContractorFirm(db, "usr_rb_pm", "rb_pm@test.lk", "org_rb", "RB Builders", "BRN-RB-1", "Verified", now);
            await db.SaveChangesAsync();

            var ownerToken = await SignInPasswordAsync(client, "rb_owner@test.lk", "RbOwner#2026!");
            var pmToken = await SignInPasswordAsync(client, "rb_pm@test.lk", "ContractorPass#2026!");

            var pResp = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/owner/projects", ownerToken, new { title = "Rollback Villa", district = "Kandy", location = "Peradeniya", projectType = "Residential" });
            projectId = (await pResp.Content.ReadFromJsonAsync<OwnerProjectDetail>())!.ProjectId;

            var tResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders", ownerToken, new { mode = "DirectQuotation", contractorOrgIds = new[] { "org_rb" }, submissionDeadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)).ToString("yyyy-MM-dd") });
            var receipt = (await tResp.Content.ReadFromJsonAsync<TenderRoundReceipt>())!;
            var invId = receipt.Invitations[0].InvitationId;
            var roundId = receipt.TenderRoundId;

            var qResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/tenders/{invId}/quotes", pmToken, new
            {
                proposedDurationMonths = 6,
                paymentTermsText = "Milestone",
                validityDays = 30,
                proposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)).ToString("yyyy-MM-dd"),
                estimatedCompletionDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(190)).ToString("yyyy-MM-dd"),
                boqLines = new[] { new { itemCode = "01", description = "Works", unit = "ls", quantity = "1", rateMinorUnits = "500000", amountMinorUnits = "500000", isOptional = false, sortOrder = 1 } }
            });
            var q = (await qResp.Content.ReadFromJsonAsync<QuotationDetail>())!;
            var sub = Authed(HttpMethod.Post, $"/v1/contractor/quotations/{q.QuotationId}/submit", pmToken);
            sub.Headers.TryAddWithoutValidation("If-Match", q.ETag);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(sub)).StatusCode);

            var sel = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders/{roundId}/quotes/{q.QuotationId}/select", ownerToken, new { quotationVersion = 1, agreedContractSumMinorUnits = 500000L });
            var selJson = await sel.Content.ReadFromJsonAsync<JsonElement>();
            agreementId = selJson.GetProperty("agreementId").GetString()!;
            fp = selJson.GetProperty("fingerprint").GetString()!;

            Assert.Equal(HttpStatusCode.OK, (await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/agreements/{agreementId}/sign", ownerToken, new { expectedVersion = 1, expectedFingerprint = fp })).StatusCode);

            // Second confirmation triggers simulated exception right before Commit -> 500 & full rollback
            var rollbackResp = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/contractor/agreements/{agreementId}/sign", pmToken, new { expectedVersion = 1, expectedFingerprint = fp });
            Assert.Equal(HttpStatusCode.InternalServerError, rollbackResp.StatusCode);
        }

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var proj = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId);
            var agr = await db.Set<Agreement>().AsNoTracking().SingleAsync(a => a.Id == agreementId);
            Assert.Equal("Draft", proj.Status);
            Assert.False(agr.ContractorSigned);
            Assert.Empty(await db.Set<ProjectActivationOutboxEvent>().AsNoTracking().Where(e => e.ProjectId == projectId).ToListAsync());
        }
    }

    [Dev1ResetE2eFact]
    public async Task Live_M7_01_Admin_SignIn_Mfa_Session_Enforcement_And_Boundaries()
    {
        var connectionString = RequireAuthorizedResetConnectionString();

        await ResetAndMigrateDatabaseAsync(connectionString);

        var mfaCaptures = new CapturingAdminMfaDispatcher();
        await using var factory = CreateLiveFactory(connectionString, mfaCaptures, includeSyntheticDev2Workspace: true);
        using var client = factory.CreateClient();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var passwordHasher = new Pbkdf2ContractorPasswordHasher();
            var now = DateTimeOffset.UtcNow;
            db.Users.AddRange(
                new User
                {
                    Id = "usr_admin_live",
                    FullName = "Platform Admin Live",
                    Email = "admin@buildzync.lk",
                    Phone = "+94770000001",
                    PasswordHash = passwordHasher.HashPassword("AdminSecret#2026!"),
                    AccountCategory = AccountCategories.PlatformAdmin,
                    AccountState = AccountStates.Active,
                    MfaEnabled = true,
                    RegisteredAt = now,
                    TokenVersion = 1
                },
                new User
                {
                    Id = "usr_owner_m7",
                    FullName = "Owner NonAdmin",
                    Email = "owner_m7@buildzync.lk",
                    Phone = "+94770000002",
                    PasswordHash = passwordHasher.HashPassword("OwnerPass#2026!"),
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    RegisteredAt = now,
                    TokenVersion = 1
                });
            await db.SaveChangesAsync();
        }

        // Reject client-claimed MFA bypass on sign-in
        var forgedMfaSignIn = await client.PostAsJsonAsync("/v1/auth/sign-in", new { email = "admin@buildzync.lk", password = "AdminSecret#2026!", clientClaimsMfaVerified = true });
        Assert.Equal(HttpStatusCode.Forbidden, forgedMfaSignIn.StatusCode);

        // Wrong password increments failed attempts & returns 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/v1/auth/sign-in", new { email = "admin@buildzync.lk", password = "wrong" })).StatusCode);

        // Valid Admin password issues server-side MFA challenge ONLY (no session JWT yet)
        var signInResp = await client.PostAsJsonAsync("/v1/auth/sign-in", new { email = "admin@buildzync.lk", password = "AdminSecret#2026!" });
        Assert.Equal(HttpStatusCode.OK, signInResp.StatusCode);
        var challengeJson = await signInResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(challengeJson.GetProperty("requiresMfa").GetBoolean());
        var challengeId = challengeJson.GetProperty("challengeId").GetString()!;
        var otp = mfaCaptures.LastCode.TryGetValue(challengeId, out var directCode)
            ? directCode
            : mfaCaptures.LastCodeByEmail["admin@buildzync.lk"];
        Assert.False(string.IsNullOrWhiteSpace(otp));

        // Wrong MFA code rejected 401; client-claimed MFA verify rejected 403
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { challengeId, code = "000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { challengeId, code = otp, clientClaimsVerified = true })).StatusCode);

        // Valid OTP opens privileged Admin session with amr=mfa
        var mfaVerifyResp = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { challengeId, code = otp });
        Assert.Equal(HttpStatusCode.OK, mfaVerifyResp.StatusCode);
        var adminSession = await mfaVerifyResp.Content.ReadFromJsonAsync<JsonElement>();
        var adminToken = adminSession.GetProperty("accessToken").GetString()!;
        Assert.True(adminSession.GetProperty("mfaVerified").GetBoolean());

        // Replaying consumed OTP challenge fails 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { challengeId, code = otp })).StatusCode);

        // Non-admin Owner JWT denied 403 on Admin governance route; anonymous denied 401
        var ownerToken = await SignInPasswordAsync(client, "owner_m7@buildzync.lk", "OwnerPass#2026!");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/admin/verification-queue")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authed(HttpMethod.Get, "/v1/admin/verification-queue", ownerToken))).StatusCode);

        // Verified Admin MFA JWT succeeds on Admin governance route AND is denied commercial Owner route
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authed(HttpMethod.Get, "/v1/admin/verification-queue", adminToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authed(HttpMethod.Get, "/v1/owner/projects", adminToken))).StatusCode);

        // Revoking Admin session via sign-out invalidates subsequent Admin calls immediately
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authed(HttpMethod.Post, "/v1/auth/sign-out", adminToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authed(HttpMethod.Get, "/v1/admin/verification-queue", adminToken))).StatusCode);
    }

    [Dev1ResetE2eFact]
    public async Task Live_CompanyProfile_Verification_AdminDecision_AiVault_And_TenderReads_EndToEnd()
    {
        var connectionString = RequireAuthorizedResetConnectionString();

        await ResetAndMigrateDatabaseAsync(connectionString);

        var mfaCaptures = new CapturingAdminMfaDispatcher();
        await using var factory = CreateLiveFactory(connectionString, mfaCaptures);
        using var client = factory.CreateClient();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var hasher = new Pbkdf2ContractorPasswordHasher();
            var now = DateTimeOffset.UtcNow;

            SeedContractorFirm(db, "usr_unv_pm", "pm@newco.test", "org_newco", "NewCo Builders", "BRN-NC-9001", "Unverified", now);
            db.Users.AddRange(
                new User
                {
                    Id = "usr_admin_e2e",
                    FullName = "Admin Verifier",
                    Email = "verifier@buildzync.lk",
                    Phone = "+94770000010",
                    PasswordHash = hasher.HashPassword("AdminVerify#2026!"),
                    AccountCategory = AccountCategories.PlatformAdmin,
                    AccountState = AccountStates.Active,
                    MfaEnabled = true,
                    RegisteredAt = now,
                    TokenVersion = 1
                },
                new User
                {
                    Id = "usr_owner_e2e",
                    FullName = "Owner E2E",
                    Email = "owner@e2e.test",
                    Phone = "+94770000020",
                    PasswordHash = hasher.HashPassword("OwnerE2E#2026!"),
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    RegisteredAt = now,
                    TokenVersion = 1
                });
            await db.SaveChangesAsync();
        }

        var pmToken = await SignInPasswordAsync(client, "pm@newco.test", "ContractorPass#2026!");
        var ownerToken = await SignInPasswordAsync(client, "owner@e2e.test", "OwnerE2E#2026!");

        // 1. Contractor company profile read, patch, and portfolio add/delete
        var companyGet = await client.SendAsync(Authed(HttpMethod.Get, "/v1/contractor/company", pmToken));
        Assert.Equal(HttpStatusCode.OK, companyGet.StatusCode);

        var companyPatch = await SendAuthedJsonAsync(client, HttpMethod.Patch, "/v1/contractor/company", pmToken, new
        {
            tradingName = "NewCo Builders & Co",
            locationSummary = "Colombo & Gampaha",
            bio = "Structural residential builders",
            serviceCategories = new[] { "Residential", "Commercial" },
            serviceDistricts = new[] { "Colombo", "Gampaha" },
            experienceYears = 9
        });
        Assert.Equal(HttpStatusCode.OK, companyPatch.StatusCode);
        var patchedCompany = await companyPatch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("NewCo Builders & Co", patchedCompany.GetProperty("tradingName").GetString());

        var pfCreate = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/contractor/company/portfolio", pmToken, new
        {
            title = "Nawala Residence",
            category = "Residential",
            year = "2025",
            size = "3,400 sq.ft"
        });
        Assert.Equal(HttpStatusCode.Created, pfCreate.StatusCode);
        var pfId = (await pfCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        // 2. Contractor verification submit (stays Pending Review; excluded from public directory)
        var verSubmit = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/contractor/company/verification-submissions", pmToken, new
        {
            files = new[]
            {
                new { docType = "CIDA Certificate", fileName = "cida-c4.pdf", sizeLabel = "1.2 MB" },
                new { docType = "Business Registration", fileName = "brn-pv9001.pdf", sizeLabel = "0.9 MB" }
            },
            appealStatement = "Initial verification dossier"
        });
        Assert.Equal(HttpStatusCode.Created, verSubmit.StatusCode);
        var submissionId = (await verSubmit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        var dirBefore = await client.GetFromJsonAsync<JsonElement>("/v1/public/contractors");
        Assert.DoesNotContain(dirBefore.GetProperty("items").EnumerateArray().ToArray(), c => c.GetProperty("organisationId").GetString() == "org_newco");

        // 3. Admin signs in with MFA -> checklist update -> approve Verified -> Owner Directory immediately lists org_newco
        var adminSignIn = await client.PostAsJsonAsync("/v1/auth/sign-in", new { email = "verifier@buildzync.lk", password = "AdminVerify#2026!" });
        Assert.Equal(HttpStatusCode.OK, adminSignIn.StatusCode);
        var chId = (await adminSignIn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("challengeId").GetString()!;
        var adminOtp = mfaCaptures.LastCodeByEmail["verifier@buildzync.lk"];
        var adminMfaResp = await client.PostAsJsonAsync("/v1/auth/mfa/verify", new { challengeId = chId, code = adminOtp });
        Assert.Equal(HttpStatusCode.OK, adminMfaResp.StatusCode);
        var adminToken = (await adminMfaResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        var subsResp = await client.SendAsync(Authed(HttpMethod.Get, "/v1/admin/verification-submissions", adminToken));
        Assert.Equal(HttpStatusCode.OK, subsResp.StatusCode);

        var chkReq = AuthedJson(HttpMethod.Patch, $"/v1/admin/verification-submissions/{submissionId}/checklist", adminToken, new
        {
            code = "CHK-BRN",
            @checked = true,
            notes = "BR verified",
            expectedRowVersion = 1
        });
        chkReq.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(chkReq)).StatusCode);

        var decReq = AuthedJson(HttpMethod.Post, $"/v1/admin/verification-submissions/{submissionId}/decision", adminToken, new
        {
            decision = "Verified",
            reason = "All CIDA and BR records matched.",
            expectedRowVersion = 2
        });
        decReq.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(decReq)).StatusCode);

        var dirAfter = await client.GetFromJsonAsync<JsonElement>("/v1/public/contractors");
        Assert.Contains(dirAfter.GetProperty("items").EnumerateArray().ToArray(), c => c.GetProperty("organisationId").GetString() == "org_newco");

        // 4. Company AI Vault v2.4 CRUD + query
        var vaultPut = await SendAuthedJsonAsync(client, HttpMethod.Put, "/v1/contractor/company/ai-vault", pmToken, new { pricingStyle = "Balanced", baseRatePerSqFtLkr = 7800 });
        Assert.Equal(HttpStatusCode.OK, vaultPut.StatusCode);
        var docCreate = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/contractor/company/ai-vault/documents", pmToken, new { title = "Company Slab BOQ", docType = "PastBOQ", fileName = "slab.pdf" });
        Assert.Equal(HttpStatusCode.Created, docCreate.StatusCode);
        var docId = (await docCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authed(HttpMethod.Get, "/v1/contractor/company/ai-vault/documents", pmToken))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Authed(HttpMethod.Delete, $"/v1/contractor/company/ai-vault/documents/{docId}", pmToken))).StatusCode);

        // 5. Draft mark-tender-ready -> status-history -> tender -> addenda GET -> Admin tenders & audit logs
        var draftCreate = await SendAuthedJsonAsync(client, HttpMethod.Post, "/v1/owner/projects", ownerToken, new { title = "Kandy Hill Villa", district = "Kandy", location = "Peradeniya", projectType = "Residential" });
        Assert.Equal(HttpStatusCode.Created, draftCreate.StatusCode);
        var projId = (await draftCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("projectId").GetString()!;

        Assert.Equal(HttpStatusCode.OK, (await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projId}/mark-tender-ready", ownerToken, new { })).StatusCode);
        var historyResp = await client.SendAsync(Authed(HttpMethod.Get, $"/v1/projects/{projId}/status-history", ownerToken));
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        Assert.True((await historyResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").GetArrayLength() >= 1);

        var tenderIssue = await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/projects/{projId}/tenders", ownerToken, new
        {
            mode = "DirectQuotation",
            contractorOrgIds = new[] { "org_newco" },
            submissionDeadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Created, tenderIssue.StatusCode);
        var roundId = (await tenderIssue.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tenderRoundId").GetString()!;

        Assert.Equal(HttpStatusCode.Created, (await SendAuthedJsonAsync(client, HttpMethod.Post, $"/v1/owner/tenders/{roundId}/addenda", ownerToken, new { notes = "Clarify roof truss grade" })).StatusCode);
        var addendaGet = await client.SendAsync(Authed(HttpMethod.Get, $"/v1/tenders/{roundId}/addenda", ownerToken));
        Assert.Equal(HttpStatusCode.OK, addendaGet.StatusCode);
        Assert.Equal(1, (await addendaGet.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").GetArrayLength());

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authed(HttpMethod.Get, "/v1/owner/tenders", ownerToken))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authed(HttpMethod.Get, $"/v1/owner/projects/{projId}/quotes", ownerToken))).StatusCode);

        var adminTenders = await client.SendAsync(Authed(HttpMethod.Get, "/v1/admin/tenders", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminTenders.StatusCode);
        var adminTendersJson = await adminTenders.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(adminTendersJson.GetProperty("totalCount").GetInt32() >= 1);

        var adminAudit = await client.SendAsync(Authed(HttpMethod.Get, "/v1/admin/audit-logs", adminToken));
        Assert.Equal(HttpStatusCode.OK, adminAudit.StatusCode);
        Assert.True((await adminAudit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("totalCount").GetInt32() >= 1);

        // Clean up created portfolio item before exiting
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Authed(HttpMethod.Delete, $"/v1/contractor/company/portfolio/{pfId}", pmToken))).StatusCode);
    }

    private WebApplicationFactory<Program> CreateLiveFactory(
        string connectionString,
        CapturingAdminMfaDispatcher mfaDispatcher,
        IActivationTransactionHook? txHook = null,
        bool includeSyntheticDev2Workspace = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", connectionString);
            builder.UseSetting("BuildZync:GoogleOidc:Issuer", GoogleIssuer);
            builder.UseSetting("BuildZync:GoogleOidc:OwnerFlutterAudience", OwnerAud);
            builder.UseSetting("BuildZync:GoogleOidc:ContractorAngularAudience", ContractorAud);
            builder.UseSetting("BuildZync:GoogleOidc:UseInMemoryAttemptStore", "false");
            builder.UseSetting("BuildZync:Session:Issuer", SessionIssuer);
            builder.UseSetting("BuildZync:Session:UseDevelopmentKey", "true");
            builder.UseSetting("BuildZync:Session:AllowEphemeralSigningKeyForTests", "true");
            builder.UseSetting("BuildZync:Session:EnableIssuance", "true");
            builder.UseSetting("BuildZync:EnableSyntheticFixtures", includeSyntheticDev2Workspace ? "true" : "false");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IGoogleIdTokenAuthenticator>();
                services.AddSingleton<IGoogleIdTokenAuthenticator>(
                    new IdentityModelGoogleIdTokenAuthenticator([GoogleIssuer], [_googleRsa]));
                services.RemoveAll<IAdminMfaChallengeDispatcher>();
                services.AddSingleton<IAdminMfaChallengeDispatcher>(mfaDispatcher);
                services.RemoveAll<IOtpNotificationSink>();
                services.AddSingleton<IOtpNotificationSink>(mfaDispatcher);
                if (txHook is not null)
                {
                    services.RemoveAll<IActivationTransactionHook>();
                    services.AddSingleton(txHook);
                }
            });
        });

    private static async Task<string> SignInPasswordAsync(HttpClient client, string email, string password)
    {
        var resp = await client.PostAsJsonAsync("/v1/auth/sign-in", new { email, password });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return json.TryGetProperty("session", out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested.GetProperty("accessToken").GetString()!
            : json.GetProperty("accessToken").GetString()!;
    }

    private static void SeedContractorFirm(
        BuildZyncDbContext db,
        string userId,
        string email,
        string orgId,
        string tradingName,
        string brn,
        string verificationState,
        DateTimeOffset now)
    {
        db.Users.Add(new User
        {
            Id = userId,
            FullName = tradingName + " PM",
            Email = email,
            Phone = "+94770001111",
            PasswordHash = new Pbkdf2ContractorPasswordHasher().HashPassword("ContractorPass#2026!"),
            AccountCategory = AccountCategories.ContractorPm,
            AccountState = AccountStates.Active,
            RegisteredAt = now,
            TokenVersion = 1
        });
        db.SaveChanges();

        db.Organisations.Add(new Organisation
        {
            Id = orgId,
            OwnerPmUserId = userId,
            LegalName = tradingName + " (Pvt) Ltd",
            TradingName = tradingName,
            BusinessRegNo = brn,
            CidaGrade = "C4",
            LocationSummary = "Colombo",
            HeadOfficeAddress = "Colombo 05",
            ServiceCategories = ["Residential"],
            ServiceDistricts = ["Colombo"],
            VerificationState = verificationState,
            CreatedAt = now
        });
        db.SaveChanges();

        var user = db.Users.Single(u => u.Id == userId);
        user.OrganisationId = orgId;
        db.Set<OrganisationMembership>().Add(new OrganisationMembership
        {
            Id = "mem_" + userId,
            OrgId = orgId,
            UserId = userId,
            MembershipRole = AccountCategories.ContractorPm,
            Status = "Active",
            JoinedAt = now,
            CreatedAt = now
        });
        db.Set<CompanyAiVault>().Add(new CompanyAiVault
        {
            Id = "vlt_" + orgId,
            OrgId = orgId,
            VaultName = "Vault " + orgId,
            Status = "Active",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Set<FileAsset>().Add(new FileAsset
        {
            Id = "ast_vault_" + orgId,
            OrgId = orgId,
            UploadedByUserId = userId,
            StorageState = "Active",
            AccessClass = "ContractorPrivate",
            ObjectKey = $"vault/{orgId}/seed.pdf",
            MimeType = "application/pdf",
            SizeBytes = 1024,
            Sha256 = new string('a', 64),
            CreatedAt = now
        });
        db.SaveChanges();
    }

    private static async Task<HttpResponseMessage> SendAuthedJsonAsync(
        HttpClient client, HttpMethod method, string uri, string token, object body)
    {
        using var req = AuthedJson(method, uri, token, body);
        return await client.SendAsync(req);
    }

    private static HttpRequestMessage AuthedJson(HttpMethod method, string uri, string token, object body)
    {
        var req = Authed(method, uri, token);
        req.Content = JsonContent.Create(body);
        return req;
    }

    private static HttpRequestMessage Authed(HttpMethod method, string uri, string token)
    {
        var req = new HttpRequestMessage(method, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static async Task ResetAndMigrateDatabaseAsync(string connectionString)
    {
        var validated = ValidateAuthorizedResetTarget(
            connectionString,
            Environment.GetEnvironmentVariable(ApprovalVariable));

        var options = new DbContextOptionsBuilder<BuildZyncDbContext>().UseNpgsql(validated.ConnectionString, npgsql => npgsql.UseVector()).Options;
        await using var db = new BuildZyncDbContext(options);
        var expectedEfTables = db.Model.GetEntityTypes()
            .Select(e => e.GetTableName())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Cast<string>()
            .ToHashSet(StringComparer.Ordinal);

        await using (var conn = new NpgsqlConnection(validated.ConnectionString))
        {
            await conn.OpenAsync();
            await using (var ownershipCmd = conn.CreateCommand())
            {
                ownershipCmd.CommandText = """
                    SELECT current_database() = @expectedDb
                       AND current_schema() = 'public'
                       AND COALESCE((SELECT NOT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user), false)
                       AND COALESCE((SELECT pg_has_role(current_user, d.datdba, 'MEMBER')
                                       FROM pg_catalog.pg_database d
                                      WHERE d.datname = current_database()), false)
                    """;
                var p = ownershipCmd.CreateParameter();
                p.ParameterName = "expectedDb";
                p.Value = validated.Database!;
                ownershipCmd.Parameters.Add(p);
                var ok = await ownershipCmd.ExecuteScalarAsync() is true;
                if (!ok)
                {
                    throw new InvalidOperationException(
                        "Reset refused: verified database identity, non-superuser role, or database ownership check failed.");
                }
            }

            var existingObjects = new List<(string Category, string Identity)>();
            await using (var catalogCmd = conn.CreateCommand())
            {
                catalogCmd.CommandText = """
                    SELECT 'schema'::text, nspname FROM pg_catalog.pg_namespace
                    WHERE nspname NOT IN ('pg_catalog', 'information_schema', 'public')
                      AND nspname <> 'pg_toast' AND nspname NOT LIKE 'pg_temp_%' AND nspname NOT LIKE 'pg_toast_temp_%'
                    UNION ALL
                    SELECT 'extension', extname FROM pg_catalog.pg_extension WHERE extname <> 'plpgsql'
                    UNION ALL
                    SELECT CASE c.relkind WHEN 'r' THEN 'table' WHEN 'v' THEN 'view' WHEN 'f' THEN 'foreign table' ELSE 'relation' END, c.relname
                    FROM pg_catalog.pg_class c
                    JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
                    """;
                await using var reader = await catalogCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    existingObjects.Add((reader.GetString(0), reader.GetString(1)));
                }
            }

            EnsureSafeCatalogForReset(existingObjects, expectedEfTables);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP SCHEMA IF EXISTS public CASCADE; CREATE SCHEMA public;";
            await cmd.ExecuteNonQueryAsync();
        }

        await db.Database.MigrateAsync();
    }

    private static string RequireAuthorizedResetConnectionString()
    {
        var validated = ValidateAuthorizedResetTarget(
            Environment.GetEnvironmentVariable(EnvVarName),
            Environment.GetEnvironmentVariable(ApprovalVariable));
        return validated.ConnectionString;
    }

    private sealed class CapturingAdminMfaDispatcher : IAdminMfaChallengeDispatcher, IOtpNotificationSink
    {
        public Dictionary<string, string> LastCode { get; } = [];
        public Dictionary<string, string> LastCodeByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask DispatchAsync(AdminMfaChallengeDispatch dispatch, CancellationToken cancellationToken = default)
        {
            LastCode[dispatch.ChallengeId] = dispatch.OneTimeCode;
            return ValueTask.CompletedTask;
        }

        public Task DeliverRegistrationOtpAsync(
            string email,
            string fullName,
            string code,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default)
        {
            LastCodeByEmail[email] = code;
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingActivationHook : IActivationTransactionHook
    {
        public void BeforeCommitActivation(string projectId, string agreementId) =>
            throw new InvalidOperationException("Simulated activation transaction failure.");
    }
}

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
[Trait("Stakeholder", "Shared")]
public sealed class Dev1ResetE2eFactAttribute : FactAttribute
{
    public Dev1ResetE2eFactAttribute()
    {
        if (!PostgresTestTargetGuard.IsAuthorizedTargetConfigured(
                TenderAgreementAdminEndToEndAcceptanceTests.CreateTargetRule(),
                TenderAgreementAdminEndToEndAcceptanceTests.EnvVarName,
                TenderAgreementAdminEndToEndAcceptanceTests.ApprovalVariable))
        {
            Skip = $"NOT_RUN. Destructive reset E2E requires explicit Dev1 authorization targeting a dedicated disposable database (e.g. {TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName}) via {TenderAgreementAdminEndToEndAcceptanceTests.EnvVarName} and {TenderAgreementAdminEndToEndAcceptanceTests.ApprovalVariable}.";
        }
    }
}
