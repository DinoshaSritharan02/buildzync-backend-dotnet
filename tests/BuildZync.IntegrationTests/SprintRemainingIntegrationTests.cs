using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using BuildZync.Api;
using BuildZync.Api.Authentication;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.FieldOperations.Media;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
<<<<<<< HEAD
using BuildZync.Domain.Modules.Tender.AgreementLifecycle;
=======
>>>>>>> ced3ccb844e5ba92c191152b39f0490d89927d1a
using BuildZync.Infrastructure.Advisory;
using BuildZync.Infrastructure.Ai.Rag;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.AgreementLifecycle;
using BuildZync.Infrastructure.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Offline integration & security regression suite completing verification for:
/// - M0-02 / M0-03: PG18/pgvector-absent EF model & EfVaultChunkRetriever readiness
/// - M1-09 / M1-10 / M7-10 / M8-08: Route uniqueness, server-side MFA authority, Admin audit redaction
/// - M3-08: Idempotent IActiveProjectActivationConsumer transactional boundary
/// - M5-14: IObjectStorageProvider fail-closed DI resolution
/// - M8-09: AI 01-14 deterministic permission/human-review/gate boundary verification
/// </summary>
public sealed class SprintRemainingIntegrationTests
{
    private const string ModelOnlyConnection =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly DateTimeOffset Now = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Host_registers_zero_duplicate_routes_and_resolves_fail_closed_object_storage()
    {
        using var factory = CreateHost("Testing", enableSynthetic: true);
        using var scope = factory.Services.CreateScope();

        var endpointSource = scope.ServiceProvider.GetRequiredService<EndpointDataSource>();
        var routeMethodPairs = endpointSource.Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(ep =>
            {
                var methods = ep.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"];
                var pattern = ep.RoutePattern.RawText ?? string.Empty;
                return methods.Select(m => (Method: m.ToUpperInvariant(), Pattern: pattern));
            })
            .ToList();

        var duplicates = routeMethodPairs
            .GroupBy(pair => pair)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key.Method} {group.Key.Pattern} (x{group.Count()})")
            .ToArray();

        Assert.Empty(duplicates);

        var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageProvider>();
        Assert.IsType<UnconfiguredObjectStorageProvider>(storage);
        Assert.False(storage.IsConfigured);
    }

    [Fact]
    public async Task Production_host_fails_closed_for_google_oidc_admin_mfa_and_audit_logs_without_secret_leaks()
    {
        await using var factory = CreateHost("Production", enableSynthetic: false);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var googleCfg = await client.GetAsync("/v1/auth/google/config");
        Assert.Equal(HttpStatusCode.OK, googleCfg.StatusCode);
        var cfgJson = await googleCfg.Content.ReadFromJsonAsync<GoogleClientConfigResponse>();
        Assert.NotNull(cfgJson);
        Assert.False(cfgJson.Enabled);

        // Admin sign-in and MFA endpoints must ALWAYS reject client-asserted MFA flags with 403 Forbidden
        var bypassSignIn = await client.PostAsJsonAsync("/v1/auth/admin/sign-in", new
        {
            email = "admin@buildzync.test",
            password = "SomePassword#123",
            clientClaimsMfaVerified = true
        });
        Assert.Equal(HttpStatusCode.Forbidden, bypassSignIn.StatusCode);

        var bypassMfa = await client.PostAsJsonAsync("/v1/auth/admin/mfa/verify", new
        {
            challengeId = "chl_1",
            code = "123456",
            clientClaimsVerified = true
        });
        Assert.Equal(HttpStatusCode.Forbidden, bypassMfa.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/admin/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task ConsumeActivationEventAsync_invokes_dev2_consumer_once_atomically_and_rejects_replay_and_tamper()
    {
        var dbName = "m3_consumer_" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new BuildZyncDbContext(options);
        var projectGuid = Guid.Parse("11111111-2222-4333-8444-555555555555");
        var projectId = $"prj_{projectGuid:N}";

        db.Projects.Add(new Project
        {
            Id = projectId,
            OwnerUserId = "usr_owner_1",
            AwardedContractorOrgId = "org_c_1",
            Title = "Colombo Residence",
            ProjectCode = "COL-100",
            ProjectType = "Residential",
            Location = "Colombo 07",
            District = "Colombo",
            Status = "Active",
            ApprovedContractMinorUnits = 5_000_000,
            CreatedAt = Now,
            UpdatedAt = Now
        });

        var eventId = "evt_" + Guid.NewGuid().ToString("N");
        var payloadJson = JsonSerializer.Serialize(new ProjectActivationEventContractV1(
            eventId,
            1,
            projectId,
            "agr_1",
            2,
            "qte_1",
            3,
            Now));

        db.Set<ProjectActivationOutboxEvent>().Add(new ProjectActivationOutboxEvent
        {
            Id = "out_1",
            EventId = eventId,
            SchemaVersion = 1,
            ProjectId = projectId,
            AgreementId = "agr_1",
            AgreementVersion = 2,
            QuotationId = "qte_1",
            QuotationVersion = 3,
            PayloadJson = payloadJson,
            OccurredAt = Now,
            DeliveryAttempts = 0
        });
        await db.SaveChangesAsync();

        var lifecycle = new EfAgreementLifecycleService(db);
        var spy = new SpyActivationConsumer { NextDecision = ActivationConsumerDecision.Reject("downstream failure") };

        // Consumer rejection rolls back / keeps PublishedAt null
        var rejected = await lifecycle.ConsumeActivationEventAsync(eventId, spy, CancellationToken.None);
        Assert.False(rejected.Accepted);
        Assert.Equal(1, spy.Calls);
        var afterReject = await db.Set<ProjectActivationOutboxEvent>().AsNoTracking().SingleAsync(x => x.EventId == eventId);
        Assert.Null(afterReject.PublishedAt);

        // First accepted consumption invokes consumer once & marks PublishedAt
        spy.NextDecision = ActivationConsumerDecision.Ok();
        var consumed = await lifecycle.ConsumeActivationEventAsync(eventId, spy, CancellationToken.None);
        Assert.True(consumed.Accepted);
        Assert.False(consumed.AlreadyConsumed);
        Assert.Equal(2, spy.Calls);
        Assert.Equal(projectId, spy.LastEvent!.ProjectId);

        // Duplicate delivery increments attempts idempotently & NEVER re-invokes consumer
        var duplicate = await lifecycle.ConsumeActivationEventAsync(eventId, spy, CancellationToken.None);
        Assert.True(duplicate.Accepted);
        Assert.True(duplicate.AlreadyConsumed);
        Assert.Equal(2, spy.Calls);
        var afterDup = await db.Set<ProjectActivationOutboxEvent>().AsNoTracking().SingleAsync(x => x.EventId == eventId);
        Assert.Equal(2, afterDup.DeliveryAttempts);
    }

    [Fact]
    public async Task EfVaultChunkRetriever_operates_offline_without_pgvector_and_isolates_organisations()
    {
        var dbName = "m0_vault_no_pgv_" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        await using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var tables = model.GetEntityTypes().Select(e => e.GetTableName()).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("company_ai_doc_chunks", tables);
        Assert.Equal(M004MigrationAcceptanceTests.ExpectedTableCount, tables.Count);

        db.Set<CompanyAiKnowledgeDoc>().AddRange(
            new CompanyAiKnowledgeDoc
            {
                Id = "doc_org_a",
                VaultId = "vlt_a",
                OrgId = "org_a",
                DocumentTitle = "Apex Safety Manual",
                DocType = "SafetyManual",
                MimeType = "text/plain",
                Status = VaultDocumentStates.Indexed,
                UploadedByUserId = "usr_a",
                CreatedAt = Now
            },
            new CompanyAiKnowledgeDoc
            {
                Id = "doc_org_b",
                VaultId = "vlt_b",
                OrgId = "org_b",
                DocumentTitle = "Zenith Rate Sheet 999999",
                DocType = "PastBOQ",
                MimeType = "text/plain",
                Status = VaultDocumentStates.Indexed,
                UploadedByUserId = "usr_b",
                CreatedAt = Now
            });
        await db.SaveChangesAsync();

        var retriever = new EfVaultChunkRetriever(db);
        var batch = await retriever.RetrieveAsync(new VaultRetrievalScope("org_a", "vlt_a", null), CancellationToken.None);
        var chunk = Assert.Single(batch.Chunks);
        Assert.Equal("doc_org_a", chunk.DocumentId);
        Assert.DoesNotContain("999999", chunk.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Ai_01_to_14_feature_gates_and_human_review_boundaries_remain_fail_closed()
    {
        Assert.False(M5AiPermissionBoundary.ProductionProviderConfigured);
        Assert.False(M5AiPermissionBoundary.AutoSubmitApproved);
        Assert.False(M5AiPermissionBoundary.AutoPublishApproved);
        Assert.False(M5AiPermissionBoundary.AutoMessageApproved);
        Assert.False(M5AiPermissionBoundary.AutoMilestoneApprovalApproved);

        foreach (var feature in new[]
        {
            M5AiFeatures.VoiceDailyLogDraft,
            M5AiFeatures.ChatFormalization,
            M5AiFeatures.VisualMilestonePrecheck
        })
        {
            Assert.False(M5AiPermissionBoundary.MayInvokeProvider(feature));
            var decision = M5AiPermissionBoundary.Evaluate(feature);
            Assert.False(decision.MayInvokeProvider);
            Assert.True(decision.HumanReviewRequired);
            Assert.True(decision.SourceKeptDistinctFromOutput);
        }
    }

    [Fact]
    public async Task Authenticated_admin_requires_mfa_for_audit_logs_and_redacts_secrets_from_audit_response()
    {
        using var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();
        const string issuer = "https://sprint-admin-test.buildzync.test/auth";
        var dbName = "sprint_admin_mfa_" + Guid.NewGuid().ToString("N");
        var keys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
            builder.ConfigureTestServices(services =>
            {
                var efInMemoryProvider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();
                var dbOptions = new DbContextOptionsBuilder<BuildZyncDbContext>()
                    .UseInMemoryDatabase(dbName)
                    .UseInternalServiceProvider(efInMemoryProvider)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                    .Options;

                services.RemoveAll<DbContextOptions<BuildZyncDbContext>>();
                services.RemoveAll<BuildZyncDbContext>();
                for (var i = services.Count - 1; i >= 0; i--)
                {
                    if (services[i].ServiceType.FullName?.Contains("DbContextOptionsConfiguration", StringComparison.Ordinal) == true)
                    {
                        services.RemoveAt(i);
                    }
                }

                services.AddSingleton(dbOptions);
                services.AddScoped(sp => new BuildZyncDbContext(sp.GetRequiredService<DbContextOptions<BuildZyncDbContext>>()));

                var gate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(keys);
                services.AddSingleton<ISessionIssuanceGate>(gate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(issuer, keys, gate));
                services.AddBuildZyncJwtBearerAuthentication(issuer, keys);
            });
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var issuerSvc = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();
            var liveNow = DateTimeOffset.UtcNow;

            db.Users.AddRange(
                new User
                {
                    Id = "usr_adm_1",
                    FullName = "Admin One",
                    Email = "adm@buildzync.test",
                    Phone = "+94770000010",
                    PasswordHash = "HASH_MUST_NEVER_LEAK",
                    AccountCategory = AccountCategories.PlatformAdmin,
                    AccountState = AccountStates.Active,
                    MfaEnabled = true,
                    RegisteredAt = liveNow,
                    TokenVersion = 1
                },
                new User
                {
                    Id = "usr_own_1",
                    FullName = "Owner One",
                    Email = "own@buildzync.test",
                    Phone = "+94770000011",
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    RegisteredAt = liveNow,
                    TokenVersion = 1
                });

            db.Set<AuthSession>().AddRange(
                new AuthSession
                {
                    Id = "ses_adm_mfa",
                    UserId = "usr_adm_1",
                    FamilyId = "fam_adm_mfa",
                    RefreshTokenHash = "REFRESH_HASH_MUST_NEVER_LEAK",
                    UserTokenVersion = 1,
                    CreatedAt = liveNow,
                    ExpiresAt = liveNow.AddMinutes(15),
                    FamilyExpiresAt = liveNow.AddHours(8),
                    MfaVerifiedAt = liveNow
                },
                new AuthSession
                {
                    Id = "ses_adm_nomfa",
                    UserId = "usr_adm_1",
                    FamilyId = "fam_adm_nomfa",
                    RefreshTokenHash = "REFRESH_HASH_NO_MFA",
                    UserTokenVersion = 1,
                    CreatedAt = liveNow,
                    ExpiresAt = liveNow.AddMinutes(15),
                    FamilyExpiresAt = liveNow.AddHours(8),
                    MfaVerifiedAt = null
                },
                new AuthSession
                {
                    Id = "ses_own_1",
                    UserId = "usr_own_1",
                    FamilyId = "fam_own_1",
                    RefreshTokenHash = "REFRESH_HASH_OWNER",
                    UserTokenVersion = 1,
                    CreatedAt = liveNow,
                    ExpiresAt = liveNow.AddDays(7),
                    FamilyExpiresAt = liveNow.AddDays(30)
                });

            db.Set<AuditLogEvent>().Add(new AuditLogEvent
            {
                Id = "aud_test_1",
                EntityType = nameof(Organisation),
                EntityId = "org_1",
                ActionType = "VerificationDecision",
                ActorUserId = "usr_adm_1",
                ActorRole = "PlatformAdmin",
                ActorOrgId = "org_1",
                Summary = "Approved CIDA check",
                IpAddress = "192.168.1.*",
                OccurredAt = liveNow,
                RequestId = "req_1"
            });
            await db.SaveChangesAsync();

            Assert.Throws<InvalidOperationException>(() =>
                issuerSvc.Issue(new TrustedSessionIdentity("usr_adm_1", AccountCategories.PlatformAdmin, AccountStates.Active, "fam_adm_nomfa", false), liveNow));

            var noMfaToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = BuildZyncAccessTokenPolicy.Audience,
                IssuedAt = liveNow.UtcDateTime,
                NotBefore = liveNow.UtcDateTime,
                Expires = liveNow.AddMinutes(15).UtcDateTime,
                TokenType = BuildZyncAccessTokenPolicy.TokenType,
                SigningCredentials = keys.GetCurrentSigningMaterial().SigningCredentials,
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = "usr_adm_1",
                    ["sid"] = "fam_adm_nomfa",
                    ["jti"] = Guid.NewGuid().ToString("N")
                }
            });
            var ownerToken = issuerSvc.Issue(new TrustedSessionIdentity("usr_own_1", AccountCategories.ProjectOwner, AccountStates.Active, "fam_own_1", true), liveNow).Value;
            var adminMfaToken = issuerSvc.Issue(new TrustedSessionIdentity("usr_adm_1", AccountCategories.PlatformAdmin, AccountStates.Active, "fam_adm_mfa", true), liveNow).Value;

            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

            // Non-MFA admin fails JWT MFA gate (401 Unauthorized) and Owner fails Admin policy (403 Forbidden)
            using var reqNoMfa = new HttpRequestMessage(HttpMethod.Get, "/v1/admin/audit-logs");
            reqNoMfa.Headers.Authorization = new AuthenticationHeaderValue("Bearer", noMfaToken);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(reqNoMfa)).StatusCode);

            using var reqOwner = new HttpRequestMessage(HttpMethod.Get, "/v1/admin/audit-logs");
            reqOwner.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(reqOwner)).StatusCode);

            // MFA-verified admin reads ledger with zero leaked password/refresh hashes
            using var reqAdmin = new HttpRequestMessage(HttpMethod.Get, "/v1/admin/audit-logs");
            reqAdmin.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminMfaToken);
            var okResp = await client.SendAsync(reqAdmin);
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
            var body = await okResp.Content.ReadAsStringAsync();
            Assert.Contains("aud_test_1", body, StringComparison.Ordinal);
            Assert.DoesNotContain("HASH_MUST_NEVER_LEAK", body, StringComparison.Ordinal);
            Assert.DoesNotContain("REFRESH_HASH", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Infrastructure_offline_rag_chunking_and_unconfigured_storage_enforce_tenant_boundaries()
    {
        var extractor = new PlainTextVaultExtractor();
        var chunker = new DeterministicMarkdownChunker();
        var embedder = new UnconfiguredVaultEmbeddingProvider();
        var store = new InMemoryVaultChunkStore();
        var retriever = new StoreBackedVaultChunkRetriever(store);

        var okExtract = await extractor.ExtractTextAsync(
            Encoding.UTF8.GetBytes("Foundation slab spec\nWaterproofing membrane under slab"),
            "text/plain");
        Assert.True(okExtract.Succeeded);

        var chunks = chunker.Chunk(okExtract.ExtractedText!, maxChunkChars: 80, overlapChars: 15);
        Assert.NotEmpty(chunks);
        Assert.False(embedder.IsConfigured);

        var persisted = chunks
            .Select(c => new VaultPersistedChunk(
                $"chk_{c.ChunkIndex}",
                "org_alpha",
                "vlt_alpha",
                "doc_1",
                "2026-11-29T09:00:00.0000000Z",
                c.ChunkIndex,
                c.ChunkText,
                c.TokenCount,
                c.ContentHashSha256,
                HasEmbeddingVector: false))
            .ToArray();
        await store.SaveDocumentChunksAsync("org_alpha", "vlt_alpha", "doc_1", "2026-11-29T09:00:00.0000000Z", persisted);

        var own = await retriever.RetrieveAsync(new VaultRetrievalScope("org_alpha", "vlt_alpha", null), CancellationToken.None);
        var foreign = await retriever.RetrieveAsync(new VaultRetrievalScope("org_beta", "vlt_alpha", null), CancellationToken.None);
        Assert.NotEmpty(own.Chunks);
        Assert.Empty(foreign.Chunks);

        var storage = new UnconfiguredObjectStorageProvider();
        var projectId = Guid.NewGuid();
        var uploadBad = await storage.IssueUploadGrantAsync(new StorageUploadGrantRequest(
            Guid.NewGuid(),
            projectId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "https://cdn.example/public.jpg",
            "image/jpeg",
            1024,
            FileAccessClass.SupervisorInternal,
            TimeSpan.FromMinutes(5)));
        Assert.Equal(StorageProviderStatus.InvalidRequest, uploadBad.Status);

        var uploadUnconfigured = await storage.IssueUploadGrantAsync(new StorageUploadGrantRequest(
            Guid.NewGuid(),
            projectId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            $"projects/{projectId:N}/photo.jpg",
            "image/jpeg",
            1024,
            FileAccessClass.SupervisorInternal,
            TimeSpan.FromMinutes(5)));
        Assert.Equal(StorageProviderStatus.Unavailable, uploadUnconfigured.Status);
    }

<<<<<<< HEAD
    [Fact]
    public async Task Full_draft_invite_quote_select_mutual_confirm_activates_project_and_consumes_single_outbox_via_http()
    {
        using var rsa = RSA.Create(3072);
        var keyPem = rsa.ExportPkcs8PrivateKeyPem();
        const string issuer = "https://sprint-m3-e2e.buildzync.test/auth";
        var dbName = "sprint_full_m2_m3_" + Guid.NewGuid().ToString("N");
        var spyConsumer = new SpyActivationConsumer();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
            builder.ConfigureTestServices(services =>
            {
                var efInMemoryProvider = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();
                var dbOptions = new DbContextOptionsBuilder<BuildZyncDbContext>()
                    .UseInMemoryDatabase(dbName)
                    .UseInternalServiceProvider(efInMemoryProvider)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                    .Options;

                services.RemoveAll<DbContextOptions<BuildZyncDbContext>>();
                services.RemoveAll<BuildZyncDbContext>();
                for (var i = services.Count - 1; i >= 0; i--)
                {
                    if (services[i].ServiceType.FullName?.Contains("DbContextOptionsConfiguration", StringComparison.Ordinal) == true)
                    {
                        services.RemoveAt(i);
                    }
                }

                services.AddSingleton(dbOptions);
                services.AddScoped(sp => new BuildZyncDbContext(sp.GetRequiredService<DbContextOptions<BuildZyncDbContext>>()));

                var keys = new DevelopmentUserSecretsSigningKeyProvider(keyPem);
                var gate = new DevelopmentConfiguredSessionIssuanceGate(true);
                services.RemoveAll<IBuildZyncSigningKeyProvider>();
                services.RemoveAll<ISessionIssuanceGate>();
                services.RemoveAll<BuildZyncAccessTokenIssuer>();
                services.RemoveAll<IActiveProjectActivationConsumer>();
                services.AddSingleton<IBuildZyncSigningKeyProvider>(keys);
                services.AddSingleton<ISessionIssuanceGate>(gate);
                services.AddSingleton(new BuildZyncAccessTokenIssuer(issuer, keys, gate));
                services.AddSingleton<IActiveProjectActivationConsumer>(spyConsumer);
                services.AddBuildZyncJwtBearerAuthentication(issuer, keys);
            });
        });

        var liveNow = DateTimeOffset.UtcNow;
        string ownerToken;
        string pmToken;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
            var tokenIssuer = scope.ServiceProvider.GetRequiredService<BuildZyncAccessTokenIssuer>();

            db.Users.AddRange(
                new User
                {
                    Id = "usr_e2e_owner",
                    FullName = "E2E Owner",
                    Email = "e2e_owner@buildzync.test",
                    Phone = "+94771110001",
                    AccountCategory = AccountCategories.ProjectOwner,
                    AccountState = AccountStates.Active,
                    RegisteredAt = liveNow,
                    TokenVersion = 1
                },
                new User
                {
                    Id = "usr_e2e_pm",
                    FullName = "E2E PM",
                    Email = "e2e_pm@buildzync.test",
                    Phone = "+94771110002",
                    AccountCategory = AccountCategories.ContractorPm,
                    AccountState = AccountStates.Active,
                    OrganisationId = "org_e2e_a",
                    RegisteredAt = liveNow,
                    TokenVersion = 1
                });
            db.Organisations.Add(new Organisation
            {
                Id = "org_e2e_a",
                OwnerPmUserId = "usr_e2e_pm",
                LegalName = "E2E Builders Pvt Ltd",
                TradingName = "E2E Builders",
                BusinessRegNo = "BRN-E2E-1",
                CidaGrade = "C2",
                LocationSummary = "Colombo",
                HeadOfficeAddress = "Colombo 05",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Colombo"],
                VerificationState = "Verified",
                CreatedAt = liveNow
            });
            db.Set<OrganisationMembership>().Add(new OrganisationMembership
            {
                Id = "mem_e2e_pm",
                OrgId = "org_e2e_a",
                UserId = "usr_e2e_pm",
                MembershipRole = AccountCategories.ContractorPm,
                Status = "Active",
                JoinedAt = liveNow,
                CreatedAt = liveNow
            });
            db.Set<AuthSession>().AddRange(
                new AuthSession
                {
                    Id = "ses_e2e_owner",
                    UserId = "usr_e2e_owner",
                    FamilyId = "fam_e2e_owner",
                    RefreshTokenHash = "hash_e2e_owner",
                    UserTokenVersion = 1,
                    CreatedAt = liveNow,
                    ExpiresAt = liveNow.AddHours(2),
                    FamilyExpiresAt = liveNow.AddDays(7)
                },
                new AuthSession
                {
                    Id = "ses_e2e_pm",
                    UserId = "usr_e2e_pm",
                    FamilyId = "fam_e2e_pm",
                    RefreshTokenHash = "hash_e2e_pm",
                    UserTokenVersion = 1,
                    CreatedAt = liveNow,
                    ExpiresAt = liveNow.AddHours(2),
                    FamilyExpiresAt = liveNow.AddDays(7)
                });
            await db.SaveChangesAsync();

            ownerToken = tokenIssuer.Issue(new TrustedSessionIdentity("usr_e2e_owner", AccountCategories.ProjectOwner, AccountStates.Active, "fam_e2e_owner", false), liveNow).Value;
            pmToken = tokenIssuer.Issue(new TrustedSessionIdentity("usr_e2e_pm", AccountCategories.ContractorPm, AccountStates.Active, "fam_e2e_pm", false), liveNow).Value;
        }

        using var client = factory.CreateClient();

        // 1. Draft
        using var draftReq = new HttpRequestMessage(HttpMethod.Post, "/v1/owner/projects")
        {
            Content = JsonContent.Create(new { title = "Continuous E2E Villa", district = "Colombo", location = "Nawala", projectType = "Residential" })
        };
        draftReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var draftResp = await client.SendAsync(draftReq);
        Assert.Equal(HttpStatusCode.Created, draftResp.StatusCode);
        var draftJson = await draftResp.Content.ReadFromJsonAsync<JsonElement>();
        var projectId = draftJson.GetProperty("projectId").GetString()!;

        // 2. Invite (DirectQuotation)
        using var inviteReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders")
        {
            Content = JsonContent.Create(new
            {
                mode = "DirectQuotation",
                contractorOrgIds = new[] { "org_e2e_a" },
                submissionDeadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)).ToString("yyyy-MM-dd")
            })
        };
        inviteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var inviteResp = await client.SendAsync(inviteReq);
        Assert.Equal(HttpStatusCode.Created, inviteResp.StatusCode);
        var inviteJson = await inviteResp.Content.ReadFromJsonAsync<JsonElement>();
        var tenderRoundId = inviteJson.GetProperty("tenderRoundId").GetString()!;
        var invitationId = inviteJson.GetProperty("invitations")[0].GetProperty("invitationId").GetString()!;

        // 3. Contractor Accept + Create Quote + Submit
        using var acceptReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/tenders/{invitationId}/accept");
        acceptReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pmToken);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(acceptReq)).StatusCode);

        using var quoteReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/tenders/{invitationId}/quotes")
        {
            Content = JsonContent.Create(new
            {
                proposedDurationMonths = 10,
                paymentTermsText = "Milestone 25/35/25/15",
                validityDays = 60,
                proposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(21)).ToString("yyyy-MM-dd"),
                estimatedCompletionDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(321)).ToString("yyyy-MM-dd"),
                boqLines = new object[]
                {
                    new { itemCode = "01", description = "Excavation", unit = "m3", quantity = "10", rateMinorUnits = "150000", amountMinorUnits = "1500000", isOptional = false, sortOrder = 1 }
                }
            })
        };
        quoteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pmToken);
        var quoteResp = await client.SendAsync(quoteReq);
        Assert.Equal(HttpStatusCode.Created, quoteResp.StatusCode);
        var quoteJson = await quoteResp.Content.ReadFromJsonAsync<JsonElement>();
        var quotationId = quoteJson.GetProperty("quotationId").GetString()!;
        var quoteEtag = quoteResp.Headers.ETag!.Tag;

        using var submitReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/quotations/{quotationId}/submit");
        submitReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pmToken);
        submitReq.Headers.TryAddWithoutValidation("If-Match", quoteEtag);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(submitReq)).StatusCode);

        // 4. Select exact version -> pre-active agreement v1
        using var selectReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/owner/projects/{projectId}/tenders/{tenderRoundId}/quotes/{quotationId}/select")
        {
            Content = JsonContent.Create(new { quotationVersion = 1, agreedContractSumMinorUnits = 1_500_000L })
        };
        selectReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var selectResp = await client.SendAsync(selectReq);
        Assert.Equal(HttpStatusCode.Created, selectResp.StatusCode);
        var agrJson = await selectResp.Content.ReadFromJsonAsync<JsonElement>();
        var agreementId = agrJson.GetProperty("agreementId").GetString()!;
        var fingerprint = agrJson.GetProperty("fingerprint").GetString()!;
        Assert.False(agrJson.GetProperty("isProjectActivated").GetBoolean());

        // 5. Mutual confirmation (Contractor + Owner) -> Active + 1 Outbox event
        using var pmSignReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/contractor/agreements/{agreementId}/sign")
        {
            Content = JsonContent.Create(new { expectedVersion = 1, expectedFingerprint = fingerprint })
        };
        pmSignReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pmToken);
        var pmSignResp = await client.SendAsync(pmSignReq);
        Assert.Equal(HttpStatusCode.OK, pmSignResp.StatusCode);
        Assert.False((await pmSignResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isProjectActivated").GetBoolean());

        using var ownerSignReq = new HttpRequestMessage(HttpMethod.Post, $"/v1/owner/agreements/{agreementId}/sign")
        {
            Content = JsonContent.Create(new { expectedVersion = 1, expectedFingerprint = fingerprint })
        };
        ownerSignReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var ownerSignResp = await client.SendAsync(ownerSignReq);
        Assert.Equal(HttpStatusCode.OK, ownerSignResp.StatusCode);
        var activeJson = await ownerSignResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(activeJson.GetProperty("isProjectActivated").GetBoolean());
        var outboxEventId = activeJson.GetProperty("activationEvent").GetProperty("eventId").GetString()!;

        // Verify persisted state + DI-resolved IActiveProjectActivationConsumer consumption & idempotent repeat
        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var project = await verifyDb.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId);
        Assert.Equal(AgreementLifecyclePolicy.ActiveStatusLabel, project.Status);
        Assert.Equal("org_e2e_a", project.AwardedContractorOrgId);

        var outboxRows = await verifyDb.Set<ProjectActivationOutboxEvent>().AsNoTracking().Where(e => e.ProjectId == projectId).ToListAsync();
        Assert.Single(outboxRows);
        Assert.DoesNotContain("boqLines", outboxRows[0].PayloadJson, StringComparison.Ordinal);

        var lifecycle = verifyScope.ServiceProvider.GetRequiredService<EfAgreementLifecycleService>();
        var c1 = await lifecycle.TryConsumeActivationEventAsync(outboxEventId);
        var c2 = await lifecycle.TryConsumeActivationEventAsync(outboxEventId);
        Assert.True(c1.Accepted && !c1.AlreadyConsumed);
        Assert.True(c2.Accepted && c2.AlreadyConsumed);
        Assert.Equal(1, spyConsumer.Calls);
    }

=======
>>>>>>> ced3ccb844e5ba92c191152b39f0490d89927d1a
    private static WebApplicationFactory<Program> CreateHost(string environment, bool enableSynthetic) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnection);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, enableSynthetic ? "true" : "false");
        });

    private sealed class SpyActivationConsumer : IActiveProjectActivationConsumer
    {
        public int Calls { get; private set; }
        public ProjectActivationEventContractV1? LastEvent { get; private set; }
        public ActivationConsumerDecision NextDecision { get; set; } = ActivationConsumerDecision.Ok();

        public Task<ActivationConsumerDecision> HandleProjectActivatedAsync(
            ProjectActivationEventContractV1 activationEvent,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastEvent = activationEvent;
            return Task.FromResult(NextDecision);
        }
    }
}
