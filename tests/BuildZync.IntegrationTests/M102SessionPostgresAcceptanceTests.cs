using BuildZync.Domain.Modules.Identity;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BuildZync.IntegrationTests;

/// <summary>
/// M1-02 PostgreSQL acceptance tests are opt-in and target one exact, separately
/// authorized, already-migrated local database. They never create a database or apply migrations.
/// </summary>
public sealed class M102SessionPostgresAcceptanceTests
{
    public const string ConnectionVariable = "BUILDZYNC_M102_SESSION_TEST_CONNECTION_STRING";
    public const string ApprovalVariable = "BUILDZYNC_M102_SESSION_TEST_APPROVED_DATABASE";
    public const string DatabaseName = "buildzync_m102_session_acceptance_20261125_61022a9";

    public static NpgsqlConnectionStringBuilder ValidateTarget(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException("M1-02 session test connection is not configured.");
        }

        NpgsqlConnectionStringBuilder target;
        try
        {
            target = new NpgsqlConnectionStringBuilder(raw);
        }
        catch
        {
            throw new InvalidOperationException("M1-02 session test connection is malformed.");
        }

        var loopback = target.Host is "127.0.0.1" or "localhost";
        if (!loopback
            || target.Port != 5432
            || !string.Equals(target.Database, DatabaseName, StringComparison.Ordinal)
            || !string.Equals(target.Username, "buildzync_m102_test", StringComparison.Ordinal)
            || !string.IsNullOrWhiteSpace(target.SearchPath)
            || !string.IsNullOrWhiteSpace(target.Options))
        {
            throw new InvalidOperationException("M1-02 writes require the exact authorized local session test database.");
        }

        return target;
    }

    public static NpgsqlConnectionStringBuilder ValidateAuthorizedTarget(string? raw, string? approvedDatabase)
    {
        var target = ValidateTarget(raw);
        if (!string.Equals(approvedDatabase, DatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("M1-02 database write approval must name the exact isolated target.");
        }

        return target;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-connection-string")]
    [InlineData("Host=remote.example;Port=5432;Database=buildzync_m102_session_acceptance_20261125_61022a9;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5433;Database=buildzync_m102_session_acceptance_20261125_61022a9;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_migration_acceptance_20261125_4d9c6a;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_dev3_local;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m102_session_acceptance_20261125_61022a9;Username=postgres")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m102_session_acceptance_20261125_61022a9;Username=other_test_role")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m102_session_acceptance_20261125_61022a9;Username=test;Search Path=other")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m102_session_acceptance_20261125_61022a9;Username=test;Options=-c search_path=other")]
    public void Database_guard_rejects_missing_or_non_authorized_targets(string? raw)
    {
        Assert.Throws<InvalidOperationException>(() => ValidateTarget(raw));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public void Database_guard_accepts_only_exact_local_target(string host)
    {
        var builder = ValidateTarget($"Host={host};Port=5432;Database={DatabaseName};Username=buildzync_m102_test");
        Assert.Equal(DatabaseName, builder.Database);
    }

    [Fact]
    public void Database_write_requires_a_separate_exact_target_approval()
    {
        var connection = $"Host=127.0.0.1;Port=5432;Database={DatabaseName};Username=buildzync_m102_test";
        Assert.Throws<InvalidOperationException>(() => ValidateAuthorizedTarget(connection, null));
        Assert.Throws<InvalidOperationException>(() => ValidateAuthorizedTarget(connection, "buildzync_m004_migration_acceptance_20261125_4d9c6a"));
        Assert.Equal(DatabaseName, ValidateAuthorizedTarget(connection, DatabaseName).Database);
    }

    [M102SessionPostgresFact]
    public async Task Session_management_is_user_scoped_and_transaction_rollback_contains_test_rows()
    {
        await using var db = await OpenVerifiedContextAsync();

        await using var transaction = await db.Database.BeginTransactionAsync();
        var now = DateTimeOffset.UtcNow;
        var user = TestUser("usr_m102_" + Guid.NewGuid().ToString("N"), now);
        var otherUser = TestUser("usr_m102_" + Guid.NewGuid().ToString("N"), now);
        db.Users.AddRange(user, otherUser);
        db.Set<AuthSession>().AddRange(
            TestSession(user.Id, "fam_current", "hash_m102_current_old_" + Guid.NewGuid().ToString("N"), now.AddHours(-1), now.AddHours(1), now.AddMinutes(-1)),
            TestSession(user.Id, "fam_current", "hash_m102_current_new_" + Guid.NewGuid().ToString("N"), now, now.AddHours(2), null),
            TestSession(user.Id, "fam_other", "hash_m102_other_old_" + Guid.NewGuid().ToString("N"), now.AddHours(-1), now.AddHours(1), now.AddMinutes(-1)),
            TestSession(user.Id, "fam_other", "hash_m102_other_new_" + Guid.NewGuid().ToString("N"), now, now.AddHours(2), null),
            TestSession(otherUser.Id, "fam_foreign", "hash_m102_foreign_" + Guid.NewGuid().ToString("N"), now, now.AddHours(2), null));
        await db.SaveChangesAsync();

        var workspace = new EfSessionManagementWorkspace(db);
        var listed = await workspace.GetActiveSessionsForUserAsync(user.Id, now);
        Assert.Equal(2, listed.Count);
        Assert.All(listed, session => Assert.Equal(user.Id, session.UserId));

        var revokedOthers = await workspace.RevokeOtherActiveFamiliesAsync(user.Id, "fam_current", now);
        Assert.Equal(1, revokedOthers);
        var otherRows = await db.Set<AuthSession>().AsNoTracking()
            .Where(session => session.UserId == user.Id && session.FamilyId == "fam_other")
            .ToArrayAsync();
        Assert.All(otherRows, session => Assert.NotNull(session.RevokedAt));

        var signedOut = await workspace.RevokeCurrentFamilyAsync(user.Id, "fam_current", now);
        Assert.Equal(1, signedOut);
        var currentRows = await db.Set<AuthSession>().AsNoTracking()
            .Where(session => session.UserId == user.Id && session.FamilyId == "fam_current")
            .ToArrayAsync();
        Assert.All(currentRows, session => Assert.NotNull(session.RevokedAt));

        var foreign = await db.Set<AuthSession>().AsNoTracking()
            .SingleAsync(session => session.UserId == otherUser.Id && session.FamilyId == "fam_foreign");
        Assert.Null(foreign.RevokedAt);

        await transaction.RollbackAsync();
    }

    [M102SessionPostgresFact]
    public async Task Refresh_rotation_persists_only_digest_and_replay_revokes_the_family()
    {
        await using var db = await OpenVerifiedContextAsync();
        var now = DateTimeOffset.UtcNow;
        var user = TestUser("usr_m102_" + Guid.NewGuid().ToString("N"), now);
        var otherUser = TestUser("usr_m102_" + Guid.NewGuid().ToString("N"), now);
        var familyId = "fam_m102_" + Guid.NewGuid().ToString("N");
        var presentedToken = "refresh_m102_" + Guid.NewGuid().ToString("N");
        db.Users.AddRange(user, otherUser);
        db.Set<AuthSession>().Add(TestSession(
            user.Id, familyId, presentedToken, now.AddMinutes(-1), now.AddHours(1), null));
        await db.SaveChangesAsync();

        try
        {
            var workspace = new EfRefreshSessionWorkspace(db);
            var command = new RefreshRotateCommand(
                presentedToken, user.Id, AccountStates.Active, 1, 1, now, now.AddDays(7));
            var crossUser = RefreshSessionRules.Rotate(command with { UserId = otherUser.Id }, workspace);
            Assert.False(crossUser.Rotated);
            Assert.Equal(RefreshRejection.CrossUser, crossUser.Rejection);
            var stillActive = await db.Set<AuthSession>().AsNoTracking()
                .SingleAsync(session => session.UserId == user.Id && session.FamilyId == familyId);
            Assert.Null(stillActive.RevokedAt);

            var rotated = RefreshSessionRules.Rotate(command, workspace);

            Assert.True(rotated.Rotated);
            Assert.NotNull(rotated.NewRefreshToken);
            Assert.Equal(familyId, rotated.FamilyId);
            Assert.False(rotated.ProductionCredentialIssued);

            var rows = await db.Set<AuthSession>().AsNoTracking()
                .Where(session => session.UserId == user.Id && session.FamilyId == familyId)
                .OrderBy(session => session.CreatedAt)
                .ToArrayAsync();
            Assert.Equal(2, rows.Length);
            var consumed = Assert.Single(rows, session => session.RefreshTokenHash == SecretDigest.Sha256Hex(presentedToken));
            Assert.NotNull(consumed.RevokedAt);
            var successor = Assert.Single(rows, session => session.RefreshTokenHash == SecretDigest.Sha256Hex(rotated.NewRefreshToken!));
            Assert.Null(successor.RevokedAt);
            Assert.DoesNotContain(presentedToken, rows.Select(session => session.RefreshTokenHash));
            Assert.DoesNotContain(rotated.NewRefreshToken!, rows.Select(session => session.RefreshTokenHash));

            var replay = RefreshSessionRules.Rotate(command with { Now = now.AddSeconds(1) }, workspace);
            Assert.False(replay.Rotated);
            Assert.Null(replay.NewRefreshToken);
            Assert.Equal(RefreshRejection.Replayed, replay.Rejection);
            Assert.True(replay.FamilyRevoked);

            var afterReplay = await db.Set<AuthSession>().AsNoTracking()
                .Where(session => session.UserId == user.Id && session.FamilyId == familyId)
                .ToArrayAsync();
            Assert.All(afterReplay, session => Assert.NotNull(session.RevokedAt));
        }
        finally
        {
            await DeleteSyntheticUserAsync(db, user.Id);
            await DeleteSyntheticUserAsync(db, otherUser.Id);
        }
    }

    [M102SessionPostgresFact]
    public async Task Concurrent_refresh_has_one_atomic_consumer_and_replay_revokes_only_its_user_family()
    {
        await using var setup = await OpenVerifiedContextAsync();
        var now = DateTimeOffset.UtcNow;
        var user = TestUser("usr_m102_" + Guid.NewGuid().ToString("N"), now);
        var otherUser = TestUser("usr_m102_" + Guid.NewGuid().ToString("N"), now);
        var familyId = "fam_m102_" + Guid.NewGuid().ToString("N");
        var foreignFamilyId = "fam_m102_" + Guid.NewGuid().ToString("N");
        var presentedToken = "refresh_m102_race_" + Guid.NewGuid().ToString("N");
        setup.Users.AddRange(user, otherUser);
        setup.Set<AuthSession>().AddRange(
            TestSession(user.Id, familyId, presentedToken, now, now.AddHours(1), null),
            TestSession(otherUser.Id, foreignFamilyId, "refresh_m102_foreign_" + Guid.NewGuid().ToString("N"), now, now.AddHours(1), null));
        await setup.SaveChangesAsync();
        var options = setup.Database.GetDbConnection().ConnectionString;
        using var barrier = new Barrier(2);

        try
        {
            Task<RefreshRotateResult> RunCompetitor() => Task.Run(() =>
            {
                using var db = new BuildZyncDbContext(new DbContextOptionsBuilder<BuildZyncDbContext>()
                    .UseNpgsql(options)
                    .Options);
                var workspace = new FirstFindBarrierWorkspace(new EfRefreshSessionWorkspace(db), barrier);
                return RefreshSessionRules.Rotate(new RefreshRotateCommand(
                    presentedToken, user.Id, AccountStates.Active, 1, 1, now, now.AddDays(7)), workspace);
            });

            var results = await Task.WhenAll(RunCompetitor(), RunCompetitor());
            Assert.Single(results, result => result.Rotated);
            Assert.Single(results, result => !result.Rotated);
            Assert.Contains(results, result => result.Rejection == RefreshRejection.Replayed);
            Assert.All(results.Where(result => !result.Rotated), result => Assert.Null(result.NewRefreshToken));

            var rows = await setup.Set<AuthSession>().AsNoTracking()
                .Where(session => session.UserId == user.Id && session.FamilyId == familyId)
                .ToArrayAsync();
            Assert.Equal(2, rows.Length);
            Assert.All(rows, session => Assert.NotNull(session.RevokedAt));

            var foreign = await setup.Set<AuthSession>().AsNoTracking()
                .SingleAsync(session => session.UserId == otherUser.Id && session.FamilyId == foreignFamilyId);
            Assert.Null(foreign.RevokedAt);
        }
        finally
        {
            await DeleteSyntheticUserAsync(setup, user.Id);
            await DeleteSyntheticUserAsync(setup, otherUser.Id);
        }
    }

    [M102SessionPostgresFact]
    public async Task Failed_successor_insert_rolls_back_consumption_and_expired_or_revoked_credentials_are_rejected()
    {
        await using var db = await OpenVerifiedContextAsync();
        var now = DateTimeOffset.UtcNow;
        var user = TestUser("usr_m102_" + Guid.NewGuid().ToString("N"), now);
        var rollbackFamily = "fam_m102_" + Guid.NewGuid().ToString("N");
        var expiredFamily = "fam_m102_" + Guid.NewGuid().ToString("N");
        var revokedFamily = "fam_m102_" + Guid.NewGuid().ToString("N");
        var currentToken = "refresh_m102_rollback_" + Guid.NewGuid().ToString("N");
        var expiredToken = "refresh_m102_expired_" + Guid.NewGuid().ToString("N");
        var revokedToken = "refresh_m102_revoked_" + Guid.NewGuid().ToString("N");
        var collisionId = "ses_m102_collision_" + Guid.NewGuid().ToString("N");
        db.Users.Add(user);
        var current = TestSession(user.Id, rollbackFamily, currentToken, now, now.AddHours(1), null);
        var collision = TestSession(user.Id, rollbackFamily, "refresh_m102_collision_" + Guid.NewGuid().ToString("N"), now, now.AddHours(1), null);
        collision.Id = collisionId;
        db.Set<AuthSession>().AddRange(
            current,
            collision,
            TestSession(user.Id, expiredFamily, expiredToken, now.AddHours(-3), now.AddHours(-1), null),
            TestSession(user.Id, revokedFamily, revokedToken, now, now.AddHours(1), now.AddMinutes(-1)));
        await db.SaveChangesAsync();

        try
        {
            var connectionString = db.Database.GetDbConnection().ConnectionString;
            await using var workspaceDb = new BuildZyncDbContext(new DbContextOptionsBuilder<BuildZyncDbContext>()
                .UseNpgsql(connectionString)
                .Options);
            var workspace = new EfRefreshSessionWorkspace(workspaceDb);
            var collidingSuccessor = TestSession(
                user.Id, rollbackFamily, "refresh_m102_successor_" + Guid.NewGuid().ToString("N"), now, now.AddDays(1), null);
            collidingSuccessor.Id = collisionId;
            var detachedCurrent = await workspaceDb.Set<AuthSession>().AsNoTracking()
                .SingleAsync(session => session.Id == current.Id);
            var failure = Assert.Throws<DbUpdateException>(() =>
                workspace.TryRotateAtomically(detachedCurrent, collidingSuccessor, now));
            var postgresFailure = failure.InnerException as PostgresException;
            Assert.NotNull(postgresFailure);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, postgresFailure.SqlState);

            var afterRollback = await db.Set<AuthSession>().AsNoTracking()
                .SingleAsync(session => session.Id == current.Id);
            Assert.Null(afterRollback.RevokedAt);
            Assert.Equal(2, await db.Set<AuthSession>().CountAsync(session => session.UserId == user.Id && session.FamilyId == rollbackFamily));

            var expired = RefreshSessionRules.Rotate(new RefreshRotateCommand(
                expiredToken, user.Id, AccountStates.Active, 1, 1, now, now.AddDays(1)), workspace);
            Assert.False(expired.Rotated);
            Assert.Equal(RefreshRejection.Expired, expired.Rejection);
            Assert.Null(expired.NewRefreshToken);

            var replay = RefreshSessionRules.Rotate(new RefreshRotateCommand(
                revokedToken, user.Id, AccountStates.Active, 1, 1, now, now.AddDays(1)), workspace);
            Assert.False(replay.Rotated);
            Assert.Equal(RefreshRejection.Replayed, replay.Rejection);
            Assert.True(replay.FamilyRevoked);
            Assert.Null(replay.NewRefreshToken);
        }
        finally
        {
            await DeleteSyntheticUserAsync(db, user.Id);
        }
    }

    private async Task<BuildZyncDbContext> OpenVerifiedContextAsync()
    {
        var target = ValidateAuthorizedTarget(
            Environment.GetEnvironmentVariable(ConnectionVariable),
            Environment.GetEnvironmentVariable(ApprovalVariable));
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql(target.ConnectionString)
            .Options;
        var db = new BuildZyncDbContext(options);

        try
        {
            var serverSafety = await db.Database.SqlQuery<bool>($"""
                SELECT current_database() = {DatabaseName}
                   AND current_user = 'buildzync_m102_test'
                   AND current_schema() = 'public'
                   AND current_setting('server_version_num')::int >= 190000
                   AND COALESCE((SELECT NOT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user), false)
                   AND COALESCE((SELECT rolcanlogin FROM pg_catalog.pg_roles WHERE rolname = current_user), false)
                   AS "Value"
                """).SingleAsync();
            Assert.True(serverSafety, "Require the exact PostgreSQL 19 database, dedicated login role, and public schema before test writes.");

            var expectedMigrations = db.Database.GetMigrations().ToArray();
            var appliedMigrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.Equal(expectedMigrations, appliedMigrations);
            Assert.Equal(17, appliedMigrations.Length);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());

            var schemaReady = await db.Database.SqlQuery<bool>($"""
                SELECT to_regclass('public.users') IS NOT NULL
                   AND to_regclass('public.auth_sessions') IS NOT NULL AS "Value"
                """).SingleAsync();
            Assert.True(schemaReady, "Require the expected user and auth-session tables; this test never applies migrations.");
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    private static async Task DeleteSyntheticUserAsync(BuildZyncDbContext db, string userId)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM auth_sessions WHERE user_id = {userId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM users WHERE id = {userId}");
    }

    private static User TestUser(string id, DateTimeOffset now) => new()
    {
        Id = id,
        FullName = "M1-02 session acceptance",
        Email = id + "@example.invalid",
        Phone = "+1" + Random.Shared.Next(100000000, 999999999).ToString(),
        AccountCategory = AccountCategories.ProjectOwner,
        AccountState = AccountStates.Active,
        RegisteredAt = now
    };

    private static AuthSession TestSession(
        string userId,
        string familyId,
        string hash,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt,
        DateTimeOffset? revokedAt) => new()
    {
        Id = "ses_m102_" + Guid.NewGuid().ToString("N"),
        UserId = userId,
        RefreshTokenHash = BuildZync.Application.Identity.Sessions.SecretDigest.Sha256Hex(hash),
        FamilyId = familyId,
        CreatedAt = createdAt,
        ExpiresAt = expiresAt,
        LastUsedAt = revokedAt,
        RevokedAt = revokedAt,
        ClientLabel = "M1-02 rollback test"
    };
}

internal sealed class FirstFindBarrierWorkspace(
    IRefreshSessionWorkspace inner,
    Barrier barrier) : IRefreshSessionWorkspace
{
    private int _firstFind = 1;

    public AuthSession? FindByRefreshHash(string hash)
    {
        var session = inner.FindByRefreshHash(hash);
        if (Interlocked.Exchange(ref _firstFind, 0) == 1 && !barrier.SignalAndWait(TimeSpan.FromSeconds(15)))
        {
            throw new TimeoutException("Both PostgreSQL refresh contenders did not reach the consume boundary.");
        }

        return session;
    }

    public void Revoke(AuthSession session, DateTimeOffset at) => inner.Revoke(session, at);
    public void RevokeFamily(string familyId, DateTimeOffset at) => inner.RevokeFamily(familyId, at);
    public void Add(AuthSession session) => inner.Add(session);
    public bool TryRotateAtomically(AuthSession current, AuthSession replacement, DateTimeOffset at) =>
        inner.TryRotateAtomically(current, replacement, at);
}

public sealed class M102SessionPostgresFactAttribute : FactAttribute
{
    public M102SessionPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(M102SessionPostgresAcceptanceTests.ConnectionVariable))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(M102SessionPostgresAcceptanceTests.ApprovalVariable)))
        {
            Skip = $"Set both {M102SessionPostgresAcceptanceTests.ConnectionVariable} and {M102SessionPostgresAcceptanceTests.ApprovalVariable} for the explicitly authorized exact M1-02 test database to run this write test.";
        }
    }
}
