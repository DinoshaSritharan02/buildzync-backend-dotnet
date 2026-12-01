using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Opt-in PostgreSQL 18 acceptance test suite for M1-01 persistence and replay defense.
/// STRICT GOVERNANCE RULE:
/// These tests are opt-in and DO NOT run against local development or baseline databases.
/// They require an explicitly authorized disposable database connection string targeting
/// 'buildzync_m1_auth_test' via the BUILDZYNC_M1_AUTH_TEST_CONNECTION_STRING environment variable.
/// In default test runs, database-backed cases are visibly SKIPPED (not silently passed).
/// </summary>
[Trait("Stakeholder", "Shared")]
public sealed class PostgresOidcAttemptPersistenceAcceptanceTests
{
    public const string EnvVarName = "BUILDZYNC_M1_AUTH_TEST_CONNECTION_STRING";
    public const string ApprovalVariable = "BUILDZYNC_M1_AUTH_TEST_APPROVED_DATABASE";
    public const string AuthorizedDatabaseName = "buildzync_m1_auth_test";
    public const string AuthorizedHostName = "localhost";

    private static readonly PostgresTargetRule M1TargetRule = new(
        "M1-01",
        [AuthorizedDatabaseName],
        RequireApprovalMatch: true);

    public static bool IsDatabaseTestingAuthorized() => IsDatabaseTestingAuthorized(null);

    internal static bool IsDatabaseTestingAuthorized(Func<string, string?>? readEnv) =>
        PostgresTestTargetGuard.IsAuthorizedTargetConfigured(M1TargetRule, EnvVarName, ApprovalVariable, readEnv);

    internal static NpgsqlConnectionStringBuilder ValidateAndAuthorizeEnvironment(Func<string, string?>? readEnv = null)
    {
        var getVar = readEnv ?? Environment.GetEnvironmentVariable;
        return PostgresTestTargetGuard.RequireApprovedTarget(
            M1TargetRule,
            getVar(EnvVarName),
            getVar(ApprovalVariable),
            getVar);
    }

    public static NpgsqlConnectionStringBuilder ValidateAndAuthorizeConnectionString(
        string? connectionString,
        string expectedDatabase = AuthorizedDatabaseName,
        string expectedHost = AuthorizedHostName)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("Connection string is missing or empty.", nameof(connectionString));
        }

        NpgsqlConnectionStringBuilder parsed;
        try
        {
            parsed = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (Exception)
        {
            throw new ArgumentException("Connection string is malformed.", nameof(connectionString));
        }

        if (string.IsNullOrWhiteSpace(parsed.Host))
        {
            throw new InvalidOperationException("Connection string must specify an explicit Host.");
        }

        if (string.IsNullOrWhiteSpace(parsed.Database))
        {
            throw new InvalidOperationException("Connection string must specify an explicit Database.");
        }

        var normalizedDb = parsed.Database.Trim().ToLowerInvariant();
        if (normalizedDb is "buildzync_dev" or "buildzync_m0_fresh_test"
            || PostgresTestTargetGuard.ProtectedDatabases.Contains(normalizedDb))
        {
            throw new InvalidOperationException(
                $"Access to protected database '{parsed.Database}' is strictly prohibited.");
        }

        if (!string.Equals(normalizedDb, expectedDatabase.Trim().ToLowerInvariant(), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Database '{parsed.Database}' does not match the authorized disposable target '{expectedDatabase}'.");
        }

        var normalizedHost = parsed.Host.Trim().ToLowerInvariant();
        if (normalizedHost != expectedHost.Trim().ToLowerInvariant() && normalizedHost != "127.0.0.1")
        {
            throw new InvalidOperationException(
                $"Host '{parsed.Host}' does not match the authorized target host '{expectedHost}'.");
        }

        return PostgresTestTargetGuard.RequireApprovedTarget(
            new PostgresTargetRule("M1-01", [expectedDatabase], RequireApprovalMatch: false),
            connectionString,
            approvalValue: null);
    }

    public static string CreateSha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // =========================================================================
    // Part 1: Offline Connection String Guard & Validator Tests
    // =========================================================================

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Guard_rejects_missing_connection_string(string? connectionString)
    {
        Assert.Throws<ArgumentException>(() =>
            ValidateAndAuthorizeConnectionString(connectionString));
    }

    [Fact]
    public void Guard_rejects_malformed_connection_string()
    {
        Assert.Throws<ArgumentException>(() =>
            ValidateAndAuthorizeConnectionString("not a connection string;invalid;;;"));
    }

    [Theory]
    [InlineData("Host=localhost;Database=buildzync_dev;Username=app;Password=pass")]
    [InlineData("Host=localhost;Database=BUILDZYNC_DEV;Username=app;Password=pass")]
    [InlineData("Host=localhost;Database=buildzync_m0_fresh_test;Username=app;Password=pass")]
    [InlineData("Host=localhost;Database=BUILDZYNC_M0_FRESH_TEST;Username=app;Password=pass")]
    public void Guard_strictly_protects_dev_and_baseline_databases(string protectedConnStr)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ValidateAndAuthorizeConnectionString(protectedConnStr));

        Assert.Contains("strictly prohibited", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Host=localhost;Database=other_test_db;Username=app;Password=pass")]
    [InlineData("Host=localhost;Database=buildzync_staging;Username=app;Password=pass")]
    public void Guard_rejects_unauthorized_database_targets(string unauthorizedConnStr)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ValidateAndAuthorizeConnectionString(unauthorizedConnStr));

        Assert.Contains("does not match the authorized disposable target", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Guard_rejects_unauthorized_remote_hosts()
    {
        var connStr = "Host=remote-db.example.com;Database=buildzync_m1_auth_test;Username=app;Password=pass";
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ValidateAndAuthorizeConnectionString(connStr));

        Assert.Contains("does not match the authorized target host", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Host=localhost;Database=buildzync_m1_auth_test;Username=test_app;Password=test_pass")]
    [InlineData("Host=127.0.0.1;Database=buildzync_m1_auth_test;Username=test_app;Password=test_pass")]
    [InlineData("Server=localhost;Database=buildzync_m1_auth_test;User Id=test_app;Password=test_pass")]
    public void Guard_accepts_valid_authorized_disposable_target(string validConnStr)
    {
        var builder = ValidateAndAuthorizeConnectionString(validConnStr);

        Assert.Equal(AuthorizedDatabaseName, builder.Database);
        Assert.True(builder.Host == "localhost" || builder.Host == "127.0.0.1");
    }

    [Fact]
    public void CreateSha256Hex_produces_exact_64_character_hexadecimal_string()
    {
        var hex1 = CreateSha256Hex("test-synthetic-proof-1");
        var hex2 = CreateSha256Hex("test-synthetic-proof-2");

        Assert.Equal(64, hex1.Length);
        Assert.Equal(64, hex2.Length);
        Assert.NotEqual(hex1, hex2);
        Assert.Matches("^[0-9a-f]{64}$", hex1);
        Assert.Matches("^[0-9a-f]{64}$", hex2);
    }

    // =========================================================================
    // Part 2: PostgreSQL 18 Disposable Database Acceptance Cases
    // Decorated with [PostgresAcceptanceFact] so they are VISIBLY SKIPPED
    // during default runs when BUILDZYNC_M1_AUTH_TEST_CONNECTION_STRING is unset.
    // =========================================================================

    [PostgresAcceptanceFact]
    public async Task Disposable_database_first_consumption_persists_verified_claims_and_tickets()
    {
        var builder = ValidateAndAuthorizeEnvironment();

        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql(builder.ConnectionString, npgsql => npgsql.UseVector())
            .Options;

        var now = DateTimeOffset.UtcNow;
        var attemptId = "att_consume_" + Guid.NewGuid().ToString("N");
        var stateHash = CreateSha256Hex("state-" + Guid.NewGuid().ToString("N"));
        var nonceHash = CreateSha256Hex("nonce-" + Guid.NewGuid().ToString("N"));
        var proofFingerprint = CreateSha256Hex("proof-" + Guid.NewGuid().ToString("N"));
        var ticketHash = CreateSha256Hex("ticket-" + Guid.NewGuid().ToString("N"));
        var ticketExpiresAt = now.AddMinutes(15);

        try
        {
            using (var setupContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(setupContext);
                store.Add(new OidcLoginAttempt
                {
                    AttemptId = attemptId,
                    State = stateHash,
                    Nonce = nonceHash,
                    ClientPlatform = "FlutterOwner",
                    RequestedCategory = "OWNER",
                    ExpectedAudience = "owner-client-id",
                    ExpiresAt = now.AddMinutes(5),
                    Consumed = false
                });
            }

            // 1. Consume attempt atomically with claims and ticket
            using (var consumeContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(consumeContext);
                var consumed = store.TryConsumeAtomic(
                    attemptId,
                    proofFingerprint,
                    now,
                    verifiedIssuer: "https://accounts.google.com",
                    verifiedSubject: "google_sub_1001",
                    verifiedEmail: "owner@buildzync.com",
                    emailVerifiedAtProof: true,
                    onboardingTicketHash: ticketHash,
                    ticketExpiresAt: ticketExpiresAt);

                Assert.True(consumed);
            }

            // 2. Verify persisted row in a fresh independent DbContext
            using (var verifyContext = new BuildZyncDbContext(options))
            {
                var persisted = await verifyContext.OidcLoginAttempts
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == attemptId);

                Assert.NotNull(persisted);
                Assert.NotNull(persisted.ConsumedAt);
                Assert.True(persisted.ConsumedAt <= now);
                Assert.Equal(proofFingerprint, persisted.ProofFingerprint?.Trim());
                Assert.Equal("https://accounts.google.com", persisted.VerifiedIssuer);
                Assert.Equal("google_sub_1001", persisted.VerifiedSubject);
                Assert.Equal("owner@buildzync.com", persisted.VerifiedEmail);
                Assert.True(persisted.EmailVerifiedAtProof);
                Assert.Equal(ticketHash, persisted.OnboardingTicketHash?.Trim());
                Assert.NotNull(persisted.TicketExpiresAt);
                Assert.Null(persisted.TicketRedeemedAt);
            }
        }
        finally
        {
            await DeleteSyntheticAttemptsAsync(options, attemptId);
        }
    }

    [PostgresAcceptanceFact]
    public async Task Disposable_database_duplicate_proof_rejected_leaves_row_unconsumed_and_allows_fresh_retry()
    {
        var builder = ValidateAndAuthorizeEnvironment();

        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql(builder.ConnectionString, npgsql => npgsql.UseVector())
            .Options;

        var now = DateTimeOffset.UtcNow;
        var attemptId1 = "att_row1_" + Guid.NewGuid().ToString("N");
        var attemptId2 = "att_row2_" + Guid.NewGuid().ToString("N");
        var sharedProof = CreateSha256Hex("shared-proof-" + Guid.NewGuid().ToString("N"));
        var freshProof = CreateSha256Hex("fresh-proof-" + Guid.NewGuid().ToString("N"));

        try
        {
            using (var setupContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(setupContext);
                store.Add(new OidcLoginAttempt
                {
                    AttemptId = attemptId1,
                    State = CreateSha256Hex("state-1-" + Guid.NewGuid().ToString("N")),
                    Nonce = CreateSha256Hex("nonce-1-" + Guid.NewGuid().ToString("N")),
                    ClientPlatform = "FlutterOwner",
                    RequestedCategory = "OWNER",
                    ExpectedAudience = "owner-client-id",
                    ExpiresAt = now.AddMinutes(5),
                    Consumed = false
                });
                store.Add(new OidcLoginAttempt
                {
                    AttemptId = attemptId2,
                    State = CreateSha256Hex("state-2-" + Guid.NewGuid().ToString("N")),
                    Nonce = CreateSha256Hex("nonce-2-" + Guid.NewGuid().ToString("N")),
                    ClientPlatform = "FlutterOwner",
                    RequestedCategory = "OWNER",
                    ExpectedAudience = "owner-client-id",
                    ExpiresAt = now.AddMinutes(5),
                    Consumed = false
                });
            }

            // 1. First consumption succeeds
            using (var context1 = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(context1);
                var firstSuccess = store.TryConsumeAtomic(
                    attemptId1,
                    sharedProof,
                    now,
                    "https://accounts.google.com",
                    "sub_user_1",
                    "user1@buildzync.com",
                    true);

                Assert.True(firstSuccess);
            }

            // 2. Replay of sharedProof on attempt 2 is rejected by unique index ix_oidc_login_attempts_proof_fingerprint
            using (var context2 = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(context2);
                var replayRejected = store.TryConsumeAtomic(
                    attemptId2,
                    sharedProof, // Duplicate!
                    now,
                    "https://accounts.google.com",
                    "sub_user_2",
                    "user2@buildzync.com",
                    true);

                Assert.False(replayRejected);
            }

            // 3. Verify attempt 2 row remains clean and unconsumed in a fresh context
            using (var checkContext = new BuildZyncDbContext(options))
            {
                var row2 = await checkContext.OidcLoginAttempts
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == attemptId2);

                Assert.NotNull(row2);
                Assert.Null(row2.ConsumedAt);
                Assert.Null(row2.ProofFingerprint);
                Assert.Null(row2.VerifiedIssuer);
                Assert.Null(row2.VerifiedSubject);
            }

            // 4. Retry attempt 2 with a fresh, unique proof succeeds
            using (var retryContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(retryContext);
                var retrySuccess = store.TryConsumeAtomic(
                    attemptId2,
                    freshProof,
                    now,
                    "https://accounts.google.com",
                    "sub_user_2",
                    "user2@buildzync.com",
                    true);

                Assert.True(retrySuccess);
            }

            // 5. Verify attempt 2 row is now successfully consumed in fresh context
            using (var finalContext = new BuildZyncDbContext(options))
            {
                var row2 = await finalContext.OidcLoginAttempts
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == attemptId2);

                Assert.NotNull(row2);
                Assert.NotNull(row2.ConsumedAt);
                Assert.Equal(freshProof, row2.ProofFingerprint?.Trim());
            }
        }
        finally
        {
            await DeleteSyntheticAttemptsAsync(options, attemptId1, attemptId2);
        }
    }

    [PostgresAcceptanceFact]
    public async Task Disposable_database_concurrent_consumption_has_genuinely_concurrent_single_winner()
    {
        var builder = ValidateAndAuthorizeEnvironment();

        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql(builder.ConnectionString, npgsql => npgsql.UseVector())
            .Options;

        var now = DateTimeOffset.UtcNow;
        var attemptId = "att_concurrency_" + Guid.NewGuid().ToString("N");

        try
        {
            using (var setupContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(setupContext);
                store.Add(new OidcLoginAttempt
                {
                    AttemptId = attemptId,
                    State = CreateSha256Hex("state-conc-" + Guid.NewGuid().ToString("N")),
                    Nonce = CreateSha256Hex("nonce-conc-" + Guid.NewGuid().ToString("N")),
                    ClientPlatform = "FlutterOwner",
                    RequestedCategory = "OWNER",
                    ExpectedAudience = "owner-client-id",
                    ExpiresAt = now.AddMinutes(5),
                    Consumed = false
                });
            }

            const int concurrency = 5;
            using var startBarrier = new ManualResetEventSlim(false);
            var tasks = new Task<bool>[concurrency];

            for (var i = 0; i < concurrency; i++)
            {
                var taskIndex = i;
                var uniqueProof = CreateSha256Hex($"proof-conc-{taskIndex}-{Guid.NewGuid():N}");

                tasks[taskIndex] = Task.Run(() =>
                {
                    // Each concurrent task uses its own independent DbContext
                    using var taskContext = new BuildZyncDbContext(options);
                    var localStore = new EfOidcLoginAttemptStore(taskContext);

                    // Await start barrier to release all tasks at the exact same instant
                    startBarrier.Wait();

                    return localStore.TryConsumeAtomic(
                        attemptId,
                        uniqueProof,
                        now,
                        "https://accounts.google.com",
                        $"sub_winner_{taskIndex}",
                        $"winner_{taskIndex}@buildzync.com",
                        true);
                });
            }

            // Release all concurrent threads simultaneously
            startBarrier.Set();
            var results = await Task.WhenAll(tasks);

            // Exactly one winner succeeded
            Assert.Single(results, r => r == true);
            Assert.Equal(concurrency - 1, results.Count(r => r == false));

            // Verify persisted state with a fresh DbContext
            using (var verifyContext = new BuildZyncDbContext(options))
            {
                var persisted = await verifyContext.OidcLoginAttempts
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == attemptId);

                Assert.NotNull(persisted);
                Assert.NotNull(persisted.ConsumedAt);
                Assert.NotNull(persisted.ProofFingerprint);
                Assert.NotNull(persisted.VerifiedSubject);
            }
        }
        finally
        {
            await DeleteSyntheticAttemptsAsync(options, attemptId);
        }
    }

    [PostgresAcceptanceFact]
    public async Task Disposable_database_one_time_ticket_redemption_supports_post_attempt_expiry_and_rejects_expired_ticket()
    {
        var builder = ValidateAndAuthorizeEnvironment();

        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql(builder.ConnectionString, npgsql => npgsql.UseVector())
            .Options;

        var now = DateTimeOffset.UtcNow;

        // Scenario 1: Ticket redemption after attempt TTL (5 min) expires, but while ticket TTL (15 min) remains valid
        var attemptIdValid = "att_ticket_valid_" + Guid.NewGuid().ToString("N");
        var ticketHashValid = CreateSha256Hex("ticket-valid-" + Guid.NewGuid().ToString("N"));
        var attemptIdExpired = "att_ticket_exp_" + Guid.NewGuid().ToString("N");
        var ticketHashExpired = CreateSha256Hex("ticket-exp-" + Guid.NewGuid().ToString("N"));

        try
        {
            using (var setupContext = new BuildZyncDbContext(options))
            {
                // Login attempt expired 1 minute ago, but consumed 6 minutes ago; ticket valid for 9 more minutes
                setupContext.OidcLoginAttempts.Add(new OidcLoginAttemptEntity
                {
                    Id = attemptIdValid,
                    StateHash = CreateSha256Hex("state-val-" + Guid.NewGuid().ToString("N")),
                    NonceHash = CreateSha256Hex("nonce-val-" + Guid.NewGuid().ToString("N")),
                    Audience = "owner-client-id",
                    ClientPlatform = "FlutterOwner",
                    RequestedCategory = "OWNER",
                    ExpiresAt = now.AddMinutes(-1), // Attempt has expired!
                    ConsumedAt = now.AddMinutes(-6),
                    ProofFingerprint = CreateSha256Hex("proof-val-" + Guid.NewGuid().ToString("N")),
                    VerifiedIssuer = "https://accounts.google.com",
                    VerifiedSubject = "sub_ticket_valid",
                    VerifiedEmail = "valid@buildzync.com",
                    EmailVerifiedAtProof = true,
                    OnboardingTicketHash = ticketHashValid,
                    TicketExpiresAt = now.AddMinutes(9), // Ticket remains valid!
                    TicketRedeemedAt = null,
                    CreatedAt = now.AddMinutes(-6)
                });
                await setupContext.SaveChangesAsync();
            }

            // Redemption succeeds despite login-attempt expiry
            using (var redeemContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(redeemContext);
                var redeemed = store.TryRedeemOnboardingTicket(ticketHashValid, now, out var entity);

                Assert.True(redeemed);
                Assert.NotNull(entity);
                Assert.Equal(ticketHashValid, entity.OnboardingTicketHash?.Trim());
                Assert.NotNull(entity.TicketRedeemedAt);
            }

            // Second redemption of the same ticket fails (one-time redemption)
            using (var secondRedeemContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(secondRedeemContext);
                var reRedeemed = store.TryRedeemOnboardingTicket(ticketHashValid, now.AddSeconds(5), out var entity);

                Assert.False(reRedeemed);
                Assert.Null(entity);
            }

            // Scenario 2: Ticket itself has expired
            using (var setupContext = new BuildZyncDbContext(options))
            {
                setupContext.OidcLoginAttempts.Add(new OidcLoginAttemptEntity
                {
                    Id = attemptIdExpired,
                    StateHash = CreateSha256Hex("state-exp-" + Guid.NewGuid().ToString("N")),
                    NonceHash = CreateSha256Hex("nonce-exp-" + Guid.NewGuid().ToString("N")),
                    Audience = "owner-client-id",
                    ClientPlatform = "FlutterOwner",
                    RequestedCategory = "OWNER",
                    ExpiresAt = now.AddMinutes(-20),
                    ConsumedAt = now.AddMinutes(-20),
                    ProofFingerprint = CreateSha256Hex("proof-exp-" + Guid.NewGuid().ToString("N")),
                    VerifiedIssuer = "https://accounts.google.com",
                    VerifiedSubject = "sub_ticket_exp",
                    VerifiedEmail = "expired@buildzync.com",
                    EmailVerifiedAtProof = true,
                    OnboardingTicketHash = ticketHashExpired,
                    TicketExpiresAt = now.AddMinutes(-5), // Ticket itself expired 5 minutes ago!
                    TicketRedeemedAt = null,
                    CreatedAt = now.AddMinutes(-20)
                });
                await setupContext.SaveChangesAsync();
            }

            // Redemption fails because ticket is expired
            using (var expiredRedeemContext = new BuildZyncDbContext(options))
            {
                var store = new EfOidcLoginAttemptStore(expiredRedeemContext);
                var redeemed = store.TryRedeemOnboardingTicket(ticketHashExpired, now, out var entity);

                Assert.False(redeemed);
                Assert.Null(entity);
            }
        }
        finally
        {
            await DeleteSyntheticAttemptsAsync(options, attemptIdValid, attemptIdExpired);
        }
    }

    private static async Task DeleteSyntheticAttemptsAsync(
        DbContextOptions<BuildZyncDbContext> options,
        params string[] attemptIds)
    {
        if (attemptIds.Length == 0)
        {
            return;
        }

        await using var cleanupContext = new BuildZyncDbContext(options);
        await cleanupContext.OidcLoginAttempts
            .Where(attempt => attemptIds.Contains(attempt.Id))
            .ExecuteDeleteAsync();
    }
}

/// <summary>
/// Custom xUnit Fact attribute that checks if database testing is authorized.
/// If unauthorized, sets Skip reason so tests are visibly reported as SKIPPED
/// rather than silently passed via early returns.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
[Trait("Stakeholder", "Shared")]
public sealed class PostgresAcceptanceFactAttribute : FactAttribute
{
    public PostgresAcceptanceFactAttribute()
    {
        if (!PostgresOidcAttemptPersistenceAcceptanceTests.IsDatabaseTestingAuthorized())
        {
            Skip = $"PostgreSQL acceptance test skipped: Requires explicit owner authorization targeting '{PostgresOidcAttemptPersistenceAcceptanceTests.AuthorizedDatabaseName}' via {PostgresOidcAttemptPersistenceAcceptanceTests.EnvVarName} and {PostgresOidcAttemptPersistenceAcceptanceTests.ApprovalVariable}.";
        }
    }
}
