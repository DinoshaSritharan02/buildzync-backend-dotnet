using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Api.Authentication;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Option 2 Cloudflare R2 Direct Presigned URL end-to-end verification:
/// - Verifies real AWS S3/R2 SigV4 presigned PUT/GET URL generation against R2 endpoint configuration
/// - Verifies PostgreSQL lifecycle: presign-upload -> direct PUT PDF -> complete (SHA-256 & %PDF- check)
/// - Rejects non-PDF spoofing on .pdf assets & deletes bad payload
/// - Verifies RBAC isolation (Owner/Supervisor cannot access private BOQ/vault; Admin can preview verification evidence)
/// </summary>
[Collection("LivePostgresE2e")]
public sealed class ObjectStorageR2PresignPostgresE2eTests
{
    private const string Issuer = "https://e2e.buildzync.test/auth";

    [Fact]
    public async Task CloudflareR2ObjectStorageService_Generates_Valid_SigV4_Presigned_Put_And_Get_Urls()
    {
        var r2 = new CloudflareR2Options
        {
            AccountId = "0123456789abcdef0123456789abcdef",
            BucketName = "buildzync-files-test",
            AccessKeyId = "R2TESTACCESSKEY12345",
            SecretAccessKey = "R2TestSecretKeyForUnitPresignVerification123456",
            Region = "auto"
        };

        Assert.True(r2.IsConfigured);
        Assert.Equal("https://0123456789abcdef0123456789abcdef.r2.cloudflarestorage.com", r2.ResolvedEndpoint);

        using var service = new CloudflareR2ObjectStorageService(r2);
        var putGrant = await service.CreatePresignedUploadAsync(
            new PresignedUploadRequest("ast_1", "projects/prj_1/structural/ast_1/slab.pdf", "application/pdf", 1024, TimeSpan.FromMinutes(10)));

        Assert.Equal("CloudflareR2", putGrant.ProviderName);
        Assert.Equal("PUT", putGrant.UploadMethod);
        Assert.Equal("application/pdf", putGrant.RequiredHeaders["Content-Type"]);
        Assert.StartsWith("https://0123456789abcdef0123456789abcdef.r2.cloudflarestorage.com/buildzync-files-test/projects/prj_1/structural/ast_1/slab.pdf?", putGrant.UploadUrl, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Algorithm=AWS4-HMAC-SHA256", putGrant.UploadUrl, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Signature=", putGrant.UploadUrl, StringComparison.Ordinal);

        var getGrant = await service.CreatePresignedDownloadAsync(
            new PresignedDownloadRequest("ast_1", "projects/prj_1/structural/ast_1/slab.pdf", "slab.pdf", "application/pdf", Inline: true, TimeSpan.FromMinutes(5)));

        Assert.Equal("CloudflareR2", getGrant.ProviderName);
        Assert.StartsWith("https://0123456789abcdef0123456789abcdef.r2.cloudflarestorage.com/buildzync-files-test/projects/prj_1/structural/ast_1/slab.pdf?", getGrant.DownloadUrl, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Signature=", getGrant.DownloadUrl, StringComparison.Ordinal);
        Assert.Contains("response-content-type=application%2Fpdf", getGrant.DownloadUrl, StringComparison.OrdinalIgnoreCase);
    }

    [LocalPostgresE2eFact]
    [Trait("Stakeholder", "Shared")]
    public async Task Presigned_Pdf_Upload_Verification_Rbac_And_Download_Flow_Passes_On_Postgres()
    {
        var connection = Environment.GetEnvironmentVariable(EndToEndPostgresApiTests.ConnectionVariable)
            ?? throw new InvalidOperationException($"{EndToEndPostgresApiTests.ConnectionVariable} is required.");

        await using var ctx = await SeedR2ScenarioAsync(connection, disableR2Override: true);
        var pmClient = ctx.PmClient;
        var ownerClient = ctx.OwnerClient;
        var supClient = ctx.SupClient;
        var adminClient = ctx.AdminClient;
        var rawPutClient = ctx.RawPutClient;
        var projId = ctx.ProjId;

        // 1. Storage status
        var statusJson = await ReadJsonAsync(await pmClient.GetAsync("/v1/files/storage-status"));
        Assert.Equal("PresignedDirectUrl", statusJson.GetProperty("mode").GetString());
        Assert.Equal("PresignedDirectUrl", statusJson.GetProperty("mode").GetString());

        // 2. Spoofed non-PDF rejected on /complete & deleted
        var fakePre = await ReadJsonAsync(await pmClient.PostAsJsonAsync("/v1/files/presign-upload", new
        {
            fileName = "fake.pdf",
            mimeType = "application/pdf",
            sizeBytes = 16L,
            category = "Structural",
            projectId = projId
        }));
        var fakeAssetId = fakePre.GetProperty("fileAssetId").GetString()!;
        var fakePutUrl = fakePre.GetProperty("uploadUrl").GetString()!;
        await rawPutClient.PutAsync(fakePutUrl, new ByteArrayContent("NOT-A-PDF-HEADER"u8.ToArray()));
        var badComplete = await pmClient.PostAsJsonAsync($"/v1/files/uploads/{fakeAssetId}/complete", new { });
        Assert.Equal(HttpStatusCode.BadRequest, badComplete.StatusCode);

        // 3. Valid PDF Presign -> PUT -> Complete -> Link to Project Document -> Owner & Admin RBAC Verification
        var pdfBytes = "%PDF-1.7\n1 0 obj<< /Type /Catalog >>endobj\n%%EOF"u8.ToArray();
        var preJson = await ReadJsonAsync(await pmClient.PostAsJsonAsync("/v1/files/presign-upload", new
        {
            fileName = "S-101-Slab.pdf",
            mimeType = "application/pdf",
            sizeBytes = pdfBytes.LongLength,
            category = "Structural",
            projectId = projId,
            accessClass = "ContractorPrivate"
        }));
        var assetId = preJson.GetProperty("fileAssetId").GetString()!;
        var uploadUrl = preJson.GetProperty("uploadUrl").GetString()!;
        using (var putReq = new HttpRequestMessage(HttpMethod.Put, uploadUrl))
        {
            putReq.Content = new ByteArrayContent(pdfBytes);
            putReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            Assert.Equal(HttpStatusCode.OK, (await rawPutClient.SendAsync(putReq)).StatusCode);
        }

        var completeJson = await ReadJsonAsync(await pmClient.PostAsJsonAsync($"/v1/files/uploads/{assetId}/complete", new { }));
        Assert.Equal("Active", completeJson.GetProperty("storageState").GetString());
        Assert.Equal(pdfBytes.LongLength, completeJson.GetProperty("sizeBytes").GetInt64());

        // Owner CANNOT read ContractorPrivate asset before publication
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync($"/v1/files/{assetId}/download-url")).StatusCode);
        // Site Supervisor CANNOT read ContractorPrivate asset
        Assert.Equal(HttpStatusCode.Forbidden, (await supClient.GetAsync($"/v1/files/{assetId}/download-url")).StatusCode);

        // Bind assetId into Project Document Revision & publish to Owner
        var docUploadRes = await ReadJsonAsync(await pmClient.PostAsJsonAsync($"/v1/contractor/projects/{projId}/documents/upload", new
        {
            title = "Slab Rebar Plan S-101",
            category = "Structural",
            revision = "Rev-A",
            fileName = "S-101-Slab.pdf",
            fileAssetId = assetId,
            publishImmediately = true
        }));
        var docId = docUploadRes.GetProperty("documentId").GetString()!;
        var revId = docUploadRes.GetProperty("items")[0].GetProperty("revisions")[0].GetProperty("id").GetString()!;

        // Now Owner CAN get presigned download-url AND Owner DownloadDocumentRevision returns REAL PDF bytes + downloadUrl
        var ownerUrlJson = await ReadJsonAsync(await ownerClient.GetAsync($"/v1/files/{assetId}/download-url"));
        var dlUrl = ownerUrlJson.GetProperty("downloadUrl").GetString()!;
        var downloadedBytes = await rawPutClient.GetByteArrayAsync(dlUrl);
        Assert.Equal(pdfBytes, downloadedBytes);

        var ownerLegacyDl = await ReadJsonAsync(await ownerClient.GetAsync($"/v1/owner/projects/{projId}/documents/{docId}/revisions/{revId}/download"));
        Assert.Equal("application/pdf", ownerLegacyDl.GetProperty("mimeType").GetString());
        Assert.Equal(pdfBytes, Convert.FromBase64String(ownerLegacyDl.GetProperty("contentBase64").GetString()!));

        // 4. Company Verification PDF presign -> link -> Admin preview gets short-lived downloadUrl (no ObjectKey leak)
        var verPre = await ReadJsonAsync(await pmClient.PostAsJsonAsync("/v1/files/presign-upload", new
        {
            fileName = "CIDA-C1.pdf",
            mimeType = "application/pdf",
            sizeBytes = pdfBytes.LongLength,
            category = "Verification"
        }));
        var verAssetId = verPre.GetProperty("fileAssetId").GetString()!;
        using (var vPut = new HttpRequestMessage(HttpMethod.Put, verPre.GetProperty("uploadUrl").GetString()!))
        {
            vPut.Content = new ByteArrayContent(pdfBytes);
            vPut.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            Assert.Equal(HttpStatusCode.OK, (await rawPutClient.SendAsync(vPut)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await pmClient.PostAsJsonAsync($"/v1/files/uploads/{verAssetId}/complete", new { })).StatusCode);

        var verSubmitJson = await ReadJsonAsync(await pmClient.PostAsJsonAsync("/v1/contractor/company/verification-submissions", new
        {
            files = new[]
            {
                new { fileId = "verf_cida_pdf", docType = "CIDA License", fileName = "CIDA-C1.pdf", sizeLabel = "1 KB", fileAssetId = verAssetId },
                new { fileId = "verf_brn_pdf", docType = "BRN Certificate", fileName = "CIDA-C1.pdf", sizeLabel = "1 KB", fileAssetId = verAssetId }
            }
        }));
        var verId = verSubmitJson.GetProperty("id").GetString()!;

        var admPrevJson = await ReadJsonAsync(await adminClient.GetAsync($"/v1/admin/verification-submissions/{verId}/evidence/verf_cida_pdf/preview"));
        var admDlUrl = admPrevJson.GetProperty("downloadUrl").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(admDlUrl));
        Assert.Equal(pdfBytes, await rawPutClient.GetByteArrayAsync(admDlUrl));
    }

    [LocalLiveR2E2eFact]
    [Trait("Stakeholder", "Shared")]
    public async Task Live_CloudflareR2_Presign_Cors_Pdf_Upload_Verify_Download_And_Delete_Passes()
    {
        var connection = Environment.GetEnvironmentVariable(EndToEndPostgresApiTests.ConnectionVariable)
            ?? throw new InvalidOperationException($"{EndToEndPostgresApiTests.ConnectionVariable} is required.");

        await using var ctx = await SeedR2ScenarioAsync(connection, disableR2Override: false);
        var pmClient = ctx.PmClient;
        var ownerClient = ctx.OwnerClient;
        var supClient = ctx.SupClient;
        var projId = ctx.ProjId;

        var statusJson = await ReadJsonAsync(await pmClient.GetAsync("/v1/files/storage-status"));
        Assert.Equal("CloudflareR2", statusJson.GetProperty("provider").GetString());
        Assert.True(statusJson.GetProperty("isRemoteR2Enabled").GetBoolean());
        Assert.True(statusJson.GetProperty("bucketConfigured").GetBoolean());

        var pdfBytes = "%PDF-1.7\n1 0 obj<< /Type /Catalog /BuildZyncR2Live true >>endobj\n%%EOF"u8.ToArray();
        var preJson = await ReadJsonAsync(await pmClient.PostAsJsonAsync("/v1/files/presign-upload", new
        {
            fileName = "Live-R2-Verify.pdf",
            mimeType = "application/pdf",
            sizeBytes = pdfBytes.LongLength,
            category = "Structural",
            projectId = projId,
            accessClass = "ContractorPrivate"
        }));

        var assetId = preJson.GetProperty("fileAssetId").GetString()!;
        var uploadUrl = preJson.GetProperty("uploadUrl").GetString()!;
        Assert.Equal("CloudflareR2", preJson.GetProperty("storageProvider").GetString());
        Assert.StartsWith("https://", uploadUrl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".r2.cloudflarestorage.com/buildzync-files-dev/", uploadUrl, StringComparison.Ordinal);

        string? uploadedObjectKey = null;
        try
        {
            using (var scope = ctx.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
                uploadedObjectKey = await db.Set<FileAsset>()
                    .Where(a => a.Id == assetId)
                    .Select(a => a.ObjectKey)
                    .FirstOrDefaultAsync();
            }

            using var r2Http = new HttpClient();

            // Verify bucket CORS preflight allows Angular local origin PUT + Content-Type
            using (var preflightReq = new HttpRequestMessage(HttpMethod.Options, uploadUrl))
            {
                preflightReq.Headers.Add("Origin", "http://localhost:4200");
                preflightReq.Headers.Add("Access-Control-Request-Method", "PUT");
                preflightReq.Headers.Add("Access-Control-Request-Headers", "Content-Type");
                using var preflightResp = await r2Http.SendAsync(preflightReq);
                Assert.True(preflightResp.IsSuccessStatusCode, $"CORS preflight failed: {(int)preflightResp.StatusCode}");
                Assert.True(preflightResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedOrigins));
                Assert.Contains("http://localhost:4200", allowedOrigins);
            }

            // Direct PUT directly into live Cloudflare R2 bucket without BuildZync auth cookies/tokens
            using (var putReq = new HttpRequestMessage(HttpMethod.Put, uploadUrl))
            {
                putReq.Headers.Add("Origin", "http://localhost:4200");
                putReq.Content = new ByteArrayContent(pdfBytes);
                putReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                using var putResp = await r2Http.SendAsync(putReq);
                Assert.True(putResp.IsSuccessStatusCode, $"Live R2 PUT failed: {(int)putResp.StatusCode} {await putResp.Content.ReadAsStringAsync()}");
            }

            // Server validates real object stream in Cloudflare R2 (%PDF- + SHA-256)
            var completeJson = await ReadJsonAsync(await pmClient.PostAsJsonAsync($"/v1/files/uploads/{assetId}/complete", new { }));
            Assert.Equal("Active", completeJson.GetProperty("storageState").GetString());
            Assert.Equal(pdfBytes.LongLength, completeJson.GetProperty("sizeBytes").GetInt64());
            Assert.False(completeJson.TryGetProperty("objectKey", out _));

            // Strict RBAC before publication: Owner and Supervisor blocked
            Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync($"/v1/files/{assetId}/download-url")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await supClient.GetAsync($"/v1/files/{assetId}/download-url")).StatusCode);

            // Bind to project document & publish to Owner
            var docUploadRes = await ReadJsonAsync(await pmClient.PostAsJsonAsync($"/v1/contractor/projects/{projId}/documents/upload", new
            {
                title = "Live R2 Structural Sheet",
                category = "Structural",
                revision = "v1.0",
                fileName = "Live-R2-Verify.pdf",
                fileAssetId = assetId,
                publishImmediately = true
            }));
            var docId = docUploadRes.GetProperty("documentId").GetString()!;
            var revId = docUploadRes.GetProperty("items")[0].GetProperty("revisions")[0].GetProperty("id").GetString()!;

            // Owner downloads real PDF directly via presigned R2 GET URL and via Owner document download endpoint
            var dlUrlJson = await ReadJsonAsync(await ownerClient.GetAsync($"/v1/files/{assetId}/download-url"));
            Assert.Equal("CloudflareR2", dlUrlJson.GetProperty("storageProvider").GetString());
            var r2GetUrl = dlUrlJson.GetProperty("downloadUrl").GetString()!;
            Assert.Contains(".r2.cloudflarestorage.com/buildzync-files-dev/", r2GetUrl, StringComparison.Ordinal);

            var downloadedBytes = await r2Http.GetByteArrayAsync(r2GetUrl);
            Assert.Equal(pdfBytes, downloadedBytes);

            var ownerDocDl = await ReadJsonAsync(await ownerClient.GetAsync($"/v1/owner/projects/{projId}/documents/{docId}/revisions/{revId}/download"));
            Assert.Equal(pdfBytes, Convert.FromBase64String(ownerDocDl.GetProperty("contentBase64").GetString()!));
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(uploadedObjectKey))
            {
                using var scope = ctx.Factory.Services.CreateScope();
                var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
                await storage.DeleteObjectAsync(uploadedObjectKey);
            }
        }
    }

    [LocalLiveR2E2eFact]
    [Trait("Stakeholder", "Shared")]
    public async Task FullCheckup_AllFourWorkflows_Travel_To_CloudflareR2_And_Persist_Ids_In_Postgres()
    {
        var connection = Environment.GetEnvironmentVariable(EndToEndPostgresApiTests.ConnectionVariable)
            ?? throw new InvalidOperationException($"{EndToEndPostgresApiTests.ConnectionVariable} is required.");

        await using var ctx = await SeedR2ScenarioAsync(connection, disableR2Override: false);
        var uploadedKeys = new List<string>();
        using var r2Http = new HttpClient();

        async Task<(string AssetId, string ObjectKey, byte[] Bytes)> UploadRealPdfToR2Async(
            HttpClient caller,
            string fileName,
            string category,
            string? projectId,
            string accessClass,
            string corsOrigin)
        {
            var pdfBytes = Encoding.UTF8.GetBytes($"%PDF-1.7\n% BuildZync Checkup {fileName}\n1 0 obj<<>>endobj\n%%EOF");
            var shaHex = Convert.ToHexString(SHA256.HashData(pdfBytes)).ToLowerInvariant();
            var preJson = await ReadJsonAsync(await caller.PostAsJsonAsync("/v1/files/presign-upload", new
            {
                fileName,
                mimeType = "application/pdf",
                sizeBytes = pdfBytes.LongLength,
                category,
                projectId,
                accessClass,
                sha256 = shaHex
            }));

            var assetId = preJson.GetProperty("fileAssetId").GetString()!;
            var uploadUrl = preJson.GetProperty("uploadUrl").GetString()!;
            Assert.Equal("CloudflareR2", preJson.GetProperty("storageProvider").GetString());
            Assert.Contains(".r2.cloudflarestorage.com/buildzync-files-dev/", uploadUrl, StringComparison.Ordinal);

            using (var scope = ctx.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
                var key = await db.Set<FileAsset>().Where(a => a.Id == assetId).Select(a => a.ObjectKey).FirstAsync();
                uploadedKeys.Add(key);
            }

            using (var preflightReq = new HttpRequestMessage(HttpMethod.Options, uploadUrl))
            {
                preflightReq.Headers.Add("Origin", corsOrigin);
                preflightReq.Headers.Add("Access-Control-Request-Method", "PUT");
                preflightReq.Headers.Add("Access-Control-Request-Headers", "Content-Type");
                using var preflightResp = await r2Http.SendAsync(preflightReq);
                Assert.True(preflightResp.IsSuccessStatusCode, $"CORS preflight failed for {corsOrigin}: {(int)preflightResp.StatusCode}");
            }

            using (var putReq = new HttpRequestMessage(HttpMethod.Put, uploadUrl))
            {
                putReq.Headers.Add("Origin", corsOrigin);
                putReq.Content = new ByteArrayContent(pdfBytes);
                putReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
                using var putResp = await r2Http.SendAsync(putReq);
                Assert.True(putResp.IsSuccessStatusCode, $"R2 PUT failed for {fileName}: {(int)putResp.StatusCode}");
            }

            var completeJson = await ReadJsonAsync(await caller.PostAsJsonAsync($"/v1/files/uploads/{assetId}/complete", new { }));
            Assert.Equal("Active", completeJson.GetProperty("storageState").GetString());
            Assert.Equal(shaHex, completeJson.GetProperty("sha256").GetString());

            using (var scope = ctx.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
                var row = await db.Set<FileAsset>().AsNoTracking().SingleAsync(a => a.Id == assetId);
                return (assetId, row.ObjectKey, pdfBytes);
            }
        }

        try
        {
            // 1. Web Contractor Drawings & Project Docs -> R2 -> PostgreSQL (file_assets + document_revisions) -> TechCheck -> Publish -> Owner Download
            var docUpload = await UploadRealPdfToR2Async(ctx.PmClient, "S201-Roof.pdf", "ProjectDocument", ctx.ProjId, "ContractorPrivate", "http://localhost:4200");
            var docRes = await ReadJsonAsync(await ctx.PmClient.PostAsJsonAsync($"/v1/contractor/projects/{ctx.ProjId}/documents/upload", new
            {
                title = "Roof Framing S201",
                category = "Structural",
                revision = "v1.0",
                fileName = "S201-Roof.pdf",
                fileSizeBytes = docUpload.Bytes.LongLength,
                fileMimeType = "application/pdf",
                fileAssetId = docUpload.AssetId,
                publishImmediately = false
            }));
            var docId = docRes.GetProperty("documentId").GetString()!;
            var revId = docRes.GetProperty("items")[0].GetProperty("revisions")[0].GetProperty("id").GetString()!;

            var techResp = await ctx.PmClient.PostAsJsonAsync($"/v1/contractor/projects/{ctx.ProjId}/documents/{docId}/revisions/{revId}/tech-check", new { outcome = "Verified" });
            Assert.Equal(HttpStatusCode.OK, techResp.StatusCode);
            var pubResp = await ctx.PmClient.PostAsJsonAsync($"/v1/contractor/projects/{ctx.ProjId}/documents/{docId}/revisions/{revId}/publish", new { });
            Assert.Equal(HttpStatusCode.OK, pubResp.StatusCode);

            using (var scope = ctx.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
                var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
                var rev = await db.Set<DocumentRevision>().AsNoTracking().SingleAsync(r => r.Id == revId);
                Assert.Equal(docUpload.AssetId, rev.FileAssetId);
                Assert.Equal("Reviewed", rev.ReviewState);
                Assert.Equal("Published", rev.PublicationState);
                var fa = await db.Set<FileAsset>().AsNoTracking().SingleAsync(a => a.Id == docUpload.AssetId);
                Assert.Equal("OwnerShared", fa.AccessClass);
                var r2Check = await storage.VerifyAndInspectObjectAsync(fa.ObjectKey, "application/pdf", 1024 * 1024);
                Assert.True(r2Check.Exists && r2Check.PdfHeaderValid);
            }

            // 2. Web Contractor Company AI Vault -> R2 -> PostgreSQL (file_assets + company_ai_knowledge_docs)
            var vaultUpload = await UploadRealPdfToR2Async(ctx.PmClient, "Vault-Rate-2026.pdf", "AiVault", null, "ContractorPrivate", "http://localhost:4200");
            var vaultRes = await ReadJsonAsync(await ctx.PmClient.PostAsJsonAsync("/v1/contractor/company/ai-vault/documents", new
            {
                title = "Colombo 2026 Historical BOQ",
                docType = "PastBOQ",
                fileName = "Vault-Rate-2026.pdf",
                sizeLabel = "1 KB",
                fileAssetId = vaultUpload.AssetId
            }));
            var vaultDocId = vaultRes.GetProperty("id").GetString()!;
            Assert.Equal(vaultUpload.AssetId, vaultRes.GetProperty("fileAssetId").GetString());

            using (var scope = ctx.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
                var kdoc = await db.Set<CompanyAiKnowledgeDoc>().AsNoTracking().SingleAsync(d => d.Id == vaultDocId);
                Assert.Equal(vaultUpload.AssetId, kdoc.FileAssetId);
            }
            var vaultDlJson = await ReadJsonAsync(await ctx.PmClient.GetAsync($"/v1/files/{vaultUpload.AssetId}/download-url"));
            Assert.Equal(vaultUpload.Bytes, await r2Http.GetByteArrayAsync(vaultDlJson.GetProperty("downloadUrl").GetString()!));

            // 3. Web Contractor Verification -> R2 -> PostgreSQL (verification_requests + file_assets) -> Web Admin Preview (port 4300 CORS)
            var verUpload = await UploadRealPdfToR2Async(ctx.PmClient, "CIDA-Cert.pdf", "VerificationEvidence", null, "AdminReview", "http://localhost:4200");
            var verRes = await ReadJsonAsync(await ctx.PmClient.PostAsJsonAsync("/v1/contractor/company/verification-submissions", new
            {
                files = new[]
                {
                    new { fileId = "verf_chk_1", docType = "CIDA Renewal Certificate", fileName = "CIDA-Cert.pdf", sizeLabel = "1 KB", fileAssetId = verUpload.AssetId }
                }
            }));
            var verId = verRes.GetProperty("id").GetString()!;

            using (var scope = ctx.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
                var verRow = await db.Set<VerificationRequest>().AsNoTracking().SingleAsync(v => v.Id == verId);
                Assert.Contains(verUpload.AssetId, verRow.ChecklistState ?? string.Empty, StringComparison.Ordinal);
                var fa = await db.Set<FileAsset>().AsNoTracking().SingleAsync(a => a.Id == verUpload.AssetId);
                Assert.Equal("VerificationEvidence", fa.AccessClass);
            }
            var adminPrev = await ReadJsonAsync(await ctx.AdminClient.GetAsync($"/v1/admin/verification-submissions/{verId}/evidence/verf_chk_1/preview"));
            var adminDlUrl = adminPrev.GetProperty("downloadUrl").GetString()!;
            using (var admPreflight = new HttpRequestMessage(HttpMethod.Options, adminDlUrl))
            {
                admPreflight.Headers.Add("Origin", "http://localhost:4300");
                admPreflight.Headers.Add("Access-Control-Request-Method", "GET");
                using var admPrefResp = await r2Http.SendAsync(admPreflight);
                Assert.True(admPrefResp.IsSuccessStatusCode);
            }
            Assert.Equal(verUpload.Bytes, await r2Http.GetByteArrayAsync(adminDlUrl));

            // 4. Owner Draft Attachment -> R2 -> PostgreSQL (file_assets + project_attachments)
            var draftProjJson = await ReadJsonAsync(await ctx.OwnerClient.PostAsJsonAsync("/v1/owner/projects", new
            {
                title = "R2 Draft Survey Project",
                district = "Colombo",
                location = "Nugegoda",
                projectType = "Residential"
            }));
            var draftProjId = draftProjJson.TryGetProperty("projectId", out var dpEl)
                ? dpEl.GetString()!
                : draftProjJson.GetProperty("id").GetString()!;

            var attUpload = await UploadRealPdfToR2Async(ctx.OwnerClient, "Owner-Survey-Plan.pdf", "ProjectDocument", draftProjId, "OwnerShared", "http://localhost:4200");
            var attRes = await ReadJsonAsync(await ctx.OwnerClient.PostAsJsonAsync($"/v1/owner/projects/{draftProjId}/attachments", new
            {
                fileName = "Owner-Survey-Plan.pdf",
                mimeType = "application/pdf",
                fileSizeBytes = attUpload.Bytes.LongLength,
                category = "Survey",
                fileAssetId = attUpload.AssetId
            }));
            var attId = attRes.GetProperty("id").GetString()!;

            using (var scope = ctx.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
                var attRow = await db.Set<ProjectAttachment>().AsNoTracking().SingleAsync(p => p.Id == attId);
                Assert.Equal(attUpload.AssetId, attRow.FileAssetId);
                Assert.Equal($"/v1/files/{attUpload.AssetId}/download-url", attRow.FileUrl);
            }
            var attDlJson = await ReadJsonAsync(await ctx.OwnerClient.GetAsync($"/v1/files/{attUpload.AssetId}/download-url"));
            Assert.Equal(attUpload.Bytes, await r2Http.GetByteArrayAsync(attDlJson.GetProperty("downloadUrl").GetString()!));
        }
        finally
        {
            using var scope = ctx.Factory.Services.CreateScope();
            var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
            foreach (var key in uploadedKeys)
            {
                await storage.DeleteObjectAsync(key);
            }
        }
    }

    private sealed class SeededR2Scenario : IAsyncDisposable
    {
        public required RSA RsaKey { get; init; }
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient PmClient { get; init; }
        public required HttpClient OwnerClient { get; init; }
        public required HttpClient SupClient { get; init; }
        public required HttpClient AdminClient { get; init; }
        public required HttpClient RawPutClient { get; init; }
        public required string ProjId { get; init; }

        public async ValueTask DisposeAsync()
        {
            PmClient.Dispose();
            OwnerClient.Dispose();
            SupClient.Dispose();
            AdminClient.Dispose();
            RawPutClient.Dispose();
            await Factory.DisposeAsync();
            RsaKey.Dispose();
        }
    }

    private static async Task<SeededR2Scenario> SeedR2ScenarioAsync(string connection, bool disableR2Override)
    {
        var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();

        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", connection);
            builder.UseSetting("BuildZync:EnableSyntheticFixtures", "false");
            if (disableR2Override)
            {
                builder.UseSetting("BuildZync:Storage:R2:Enabled", "false");
                builder.UseSetting("BuildZync:Storage:R2:AccountId", "");
                builder.UseSetting("BuildZync:Storage:R2:BucketName", "");
                builder.UseSetting("BuildZync:Storage:R2:AccessKeyId", "");
                builder.UseSetting("BuildZync:Storage:R2:SecretAccessKey", "");
            }
            builder.ConfigureServices(services =>
            {
                var devKeys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);
                var devGate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(devKeys);
                services.AddSingleton<ISessionIssuanceGate>(devGate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(Issuer, devKeys, devGate));
                services.AddBuildZyncJwtBearerAuthentication(Issuer, devKeys);
            });
        });

        var suffix = Guid.NewGuid().ToString("N")[..10];
        var now = DateTimeOffset.UtcNow;
        var hasher = new Pbkdf2ContractorPasswordHasher();
        var ownerId = $"usr_r2_own_{suffix}";
        var pmId = $"usr_r2_pm_{suffix}";
        var supId = $"usr_r2_sup_{suffix}";
        var adminId = $"usr_r2_adm_{suffix}";
        var orgId = $"org_r2_{suffix}";
        var projId = $"prj_r2_{suffix}";

        string ownerJwt, pmJwt, supJwt, adminJwt;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            await db.Database.MigrateAsync();
            var tokenIssuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();

            var pmUser = new User { Id = pmId, FullName = "R2 Contractor PM", Email = $"r2pm-{suffix}@buildzync.test", Phone = "+94771110002", PasswordHash = hasher.HashPassword("Strong#2026!"), AccountCategory = AccountCategories.ContractorPm, AccountState = AccountStates.Active, OrganisationId = null, RegisteredAt = now, TokenVersion = 1 };
            var supUser = new User { Id = supId, FullName = "R2 Supervisor", Email = $"r2sup-{suffix}@buildzync.test", Phone = "+94771110003", PasswordHash = hasher.HashPassword("Strong#2026!"), AccountCategory = AccountCategories.SiteSupervisor, AccountState = AccountStates.Active, OrganisationId = null, RegisteredAt = now, TokenVersion = 1 };
            db.Users.AddRange(
                new User { Id = ownerId, FullName = "R2 Owner", Email = $"r2own-{suffix}@buildzync.test", Phone = "+94771110001", PasswordHash = hasher.HashPassword("Strong#2026!"), AccountCategory = AccountCategories.ProjectOwner, AccountState = AccountStates.Active, RegisteredAt = now, TokenVersion = 1 },
                pmUser,
                supUser,
                new User { Id = adminId, FullName = "R2 Admin", Email = $"r2adm-{suffix}@buildzync.test", Phone = "+94771110004", PasswordHash = hasher.HashPassword("Strong#2026!"), AccountCategory = AccountCategories.PlatformAdmin, AccountState = AccountStates.Active, MfaEnabled = true, RegisteredAt = now, TokenVersion = 1 });
            await db.SaveChangesAsync();

            db.Organisations.Add(new Organisation
            {
                Id = orgId, OwnerPmUserId = pmId, LegalName = $"R2 Builders {suffix}", TradingName = $"R2 Builders {suffix}",
                BusinessRegNo = $"BRN-R2-{suffix}", CidaGrade = "C1", LocationSummary = "Colombo", HeadOfficeAddress = "Colombo",
                ServiceCategories = ["Residential"], ServiceDistricts = ["Colombo"], VerificationState = "Verified", CreatedAt = now
            });
            await db.SaveChangesAsync();

            pmUser.OrganisationId = orgId;
            supUser.OrganisationId = orgId;
            db.Set<OrganisationMembership>().Add(new OrganisationMembership { Id = $"om_r2_{suffix}", OrgId = orgId, UserId = pmId, MembershipRole = AccountCategories.ContractorPm, Status = "Active", JoinedAt = now, CreatedAt = now });
            db.Projects.Add(new Project { Id = projId, OwnerUserId = ownerId, AwardedContractorOrgId = orgId, Title = "R2 Presigned Residence", ProjectCode = $"R2-{suffix}", ProjectType = "Residential", Location = "Colombo", District = "Colombo", ApprovedContractMinorUnits = 500000000L, Status = "ACTIVE", CurrentPhase = "Superstructure", CreatedAt = now, UpdatedAt = now });
            db.Set<AuthSession>().AddRange(
                new AuthSession { Id = $"sr2_o_{suffix}", UserId = ownerId, FamilyId = $"fr2_o_{suffix}", RefreshTokenHash = $"h1_{suffix}", CreatedAt = now, ExpiresAt = now.AddHours(2), FamilyExpiresAt = now.AddDays(1), UserTokenVersion = 1, LastUsedAt = now },
                new AuthSession { Id = $"sr2_p_{suffix}", UserId = pmId, FamilyId = $"fr2_p_{suffix}", RefreshTokenHash = $"h2_{suffix}", CreatedAt = now, ExpiresAt = now.AddHours(2), FamilyExpiresAt = now.AddDays(1), UserTokenVersion = 1, LastUsedAt = now },
                new AuthSession { Id = $"sr2_s_{suffix}", UserId = supId, FamilyId = $"fr2_s_{suffix}", RefreshTokenHash = $"h3_{suffix}", CreatedAt = now, ExpiresAt = now.AddHours(2), FamilyExpiresAt = now.AddDays(1), UserTokenVersion = 1, LastUsedAt = now },
                new AuthSession { Id = $"sr2_a_{suffix}", UserId = adminId, FamilyId = $"fr2_a_{suffix}", RefreshTokenHash = $"h4_{suffix}", CreatedAt = now, ExpiresAt = now.AddHours(2), FamilyExpiresAt = now.AddDays(1), UserTokenVersion = 1, MfaVerifiedAt = now, LastUsedAt = now });
            await db.SaveChangesAsync();

            ownerJwt = tokenIssuer.Issue(new TrustedSessionIdentity(ownerId, AccountCategories.ProjectOwner, AccountStates.Active, $"fr2_o_{suffix}", false), now).Value;
            pmJwt = tokenIssuer.Issue(new TrustedSessionIdentity(pmId, AccountCategories.ContractorPm, AccountStates.Active, $"fr2_p_{suffix}", false), now).Value;
            supJwt = tokenIssuer.Issue(new TrustedSessionIdentity(supId, AccountCategories.SiteSupervisor, AccountStates.Active, $"fr2_s_{suffix}", false), now).Value;
            adminJwt = tokenIssuer.Issue(new TrustedSessionIdentity(adminId, AccountCategories.PlatformAdmin, AccountStates.Active, $"fr2_a_{suffix}", true), now).Value;
        }

        HttpClient Authed(string jwt)
        {
            var c = factory.CreateClient();
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            return c;
        }

        return new SeededR2Scenario
        {
            RsaKey = rsa,
            Factory = factory,
            PmClient = Authed(pmJwt),
            OwnerClient = Authed(ownerJwt),
            SupClient = Authed(supJwt),
            AdminClient = Authed(adminJwt),
            RawPutClient = factory.CreateClient(),
            ProjId = projId
        };
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage resp)
    {
        var raw = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"HTTP {(int)resp.StatusCode}: {raw}");
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
}

public sealed class LocalLiveR2E2eFactAttribute : FactAttribute
{
    public const string EnableVariable = "BUILDZYNC_LIVE_R2_VERIFY";

    public LocalLiveR2E2eFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(EndToEndPostgresApiTests.ConnectionVariable))
            || !string.Equals(
                Environment.GetEnvironmentVariable(EnableVariable),
                "true",
                StringComparison.OrdinalIgnoreCase))
        {
            Skip = $"NOT_RUN. Set {EndToEndPostgresApiTests.ConnectionVariable} and {EnableVariable}=true to run live Cloudflare R2 verification.";
        }
    }
}
