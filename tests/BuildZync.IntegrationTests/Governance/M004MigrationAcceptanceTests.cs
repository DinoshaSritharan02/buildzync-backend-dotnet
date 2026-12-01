using System.Net;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BuildZync.IntegrationTests;

/// <summary>
/// M0-04 opt-in acceptance. Live tests write only to separately approved,
/// initially empty, exact-name local databases. They never create or drop a database.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M004MigrationAcceptanceTests
{
    public const string ConnectionVariable = "BUILDZYNC_M004_MIGRATION_CONNECTION_STRING";
    public const string ApprovalVariable = "BUILDZYNC_M004_APPROVED_DATABASE";
    public const string DatabaseName = "buildzync_m004_fresh_20261128";
    public const string PreviousDatabaseName = "buildzync_m004_migration_acceptance_20261125_4d9c6a";
    public const string UpgradeConnectionVariable = "BUILDZYNC_M004_UPGRADE_CONNECTION_STRING";
    public const string UpgradeApprovalVariable = "BUILDZYNC_M004_UPGRADE_APPROVED_DATABASE";
    public const string UpgradeDatabaseName = "buildzync_m004_upgrade_20261128";
    public const int MinimumPostgres18Version = 180000;
    public const int MaximumPostgres18Version = 189999;
    public const int BaselineUpgradeMigrationCount = 17;
    public const string BaselineUpgradeMigrationId = "20261124062256_AddOidcLoginAttempts";
    public const int BaselineUpgradeTableCount = 98;
    public const int BaselineUpgradeForeignKeyCount = 289;
    public const int ExpectedMigrationCount = 21;
    public const int ExpectedTableCount = 101;
    public const int ExpectedForeignKeyCount = 303;

    private const string FreshCatalogSql = """
        SELECT category, identity
        FROM (
            SELECT 'schema'::text AS category, nspname AS identity
            FROM pg_catalog.pg_namespace
            WHERE nspname NOT IN ('pg_catalog', 'information_schema', 'public')
              AND nspname <> 'pg_toast'
              AND nspname NOT LIKE 'pg_temp_%'
              AND nspname NOT LIKE 'pg_toast_temp_%'
            UNION ALL
            SELECT 'extension', extname
            FROM pg_catalog.pg_extension
            WHERE extname <> 'plpgsql'
            UNION ALL
            SELECT CASE relkind
                       WHEN 'r' THEN 'table' WHEN 'p' THEN 'partitioned table'
                       WHEN 'v' THEN 'view' WHEN 'm' THEN 'materialized view'
                       WHEN 'f' THEN 'foreign table' WHEN 'S' THEN 'sequence'
                       ELSE 'relation'
                   END, c.relname
            FROM pg_catalog.pg_class c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
            UNION ALL
            SELECT CASE WHEN p.prokind = 'p' THEN 'procedure' ELSE 'function' END, p.proname
            FROM pg_catalog.pg_proc p
            JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT CASE WHEN t.typtype = 'd' THEN 'domain' ELSE 'type' END, t.typname
            FROM pg_catalog.pg_type t
            JOIN pg_catalog.pg_namespace n ON n.oid = t.typnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'operator', o.oprname
            FROM pg_catalog.pg_operator o
            JOIN pg_catalog.pg_namespace n ON n.oid = o.oprnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'collation', c.collname
            FROM pg_catalog.pg_collation c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.collnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'conversion', c.conname
            FROM pg_catalog.pg_conversion c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.connamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'operator class', o.opcname
            FROM pg_catalog.pg_opclass o
            JOIN pg_catalog.pg_namespace n ON n.oid = o.opcnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'operator family', o.opfname
            FROM pg_catalog.pg_opfamily o
            JOIN pg_catalog.pg_namespace n ON n.oid = o.opfnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'text search parser', p.prsname
            FROM pg_catalog.pg_ts_parser p
            JOIN pg_catalog.pg_namespace n ON n.oid = p.prsnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'text search dictionary', d.dictname
            FROM pg_catalog.pg_ts_dict d
            JOIN pg_catalog.pg_namespace n ON n.oid = d.dictnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'text search template', t.tmplname
            FROM pg_catalog.pg_ts_template t
            JOIN pg_catalog.pg_namespace n ON n.oid = t.tmplnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'text search configuration', c.cfgname
            FROM pg_catalog.pg_ts_config c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.cfgnamespace
            WHERE n.nspname = 'public'
            UNION ALL
            SELECT 'large object', lom.oid::text
            FROM pg_catalog.pg_largeobject_metadata lom
            UNION ALL
            SELECT 'publication', p.pubname
            FROM pg_catalog.pg_publication p
            UNION ALL
            SELECT 'replication origin', r.roname
            FROM pg_catalog.pg_replication_origin r
            UNION ALL
            SELECT 'subscription', s.subname
            FROM pg_catalog.pg_subscription s
            UNION ALL
            SELECT 'foreign data wrapper', f.fdwname
            FROM pg_catalog.pg_foreign_data_wrapper f
            UNION ALL
            SELECT 'foreign server', s.srvname
            FROM pg_catalog.pg_foreign_server s
        ) unexpected
        ORDER BY category, identity;
        """;

    private static readonly HashSet<string> ProtectedDatabases = new(StringComparer.OrdinalIgnoreCase)
    {
        "postgres",
        "template0",
        "template1",
        "buildzync_dev",
        "buildzync_dev3_local",
        "buildzync_migration_test",
        "buildzync_m0_fresh_test",
        "buildzync_m002_pgvector_sandbox",
        "buildzync_model_check",
        PreviousDatabaseName
    };

    private static readonly string[] RedirectingEnvironmentVariables =
    [
        "PGHOST", "PGHOSTADDR", "PGPORT", "PGDATABASE", "PGUSER",
        "PGSERVICE", "PGSERVICEFILE", "PGOPTIONS", "PGPASSFILE"
    ];

    public static NpgsqlConnectionStringBuilder ValidateTarget(string? raw) =>
        ValidateTarget(raw, DatabaseName);

    public static NpgsqlConnectionStringBuilder ValidateTarget(string? raw, string expectedDatabase)
    {
        if (expectedDatabase is not (DatabaseName or UpgradeDatabaseName))
            throw new InvalidOperationException("M0-04 expected database name is not approved.");

        if (string.IsNullOrWhiteSpace(raw))
            throw new InvalidOperationException("M0-04 connection configuration is missing.");

        var trimmedStart = raw.TrimStart();
        if (trimmedStart.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            || trimmedStart.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            || trimmedStart.Contains("://", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("M0-04 connection configuration must not use a URI or redirection scheme.");
        }

        ValidateNoDuplicateOrForbiddenKeys(raw);

        NpgsqlConnectionStringBuilder target;
        try { target = new NpgsqlConnectionStringBuilder(raw); }
        catch { throw new InvalidOperationException("M0-04 connection configuration is malformed."); }

        if (string.IsNullOrWhiteSpace(target.Database)
            || ProtectedDatabases.Contains(target.Database.Trim()))
        {
            throw new InvalidOperationException("M0-04 target is not an approved disposable database.");
        }

        if (!IsApprovedLocalEndpoint(target.Host)
            || target.Port != 5432
            || !string.Equals(target.Database, expectedDatabase, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(target.Username)
            || !string.IsNullOrWhiteSpace(target.SearchPath)
            || !string.IsNullOrWhiteSpace(target.Options)
            || !string.IsNullOrWhiteSpace(target.TargetSessionAttributes)
            || target.LoadBalanceHosts)
        {
            throw new InvalidOperationException("M0-04 target is not the exact approved local database.");
        }

        return target;
    }

    internal static void EnsureNoRedirectingPostgresEnvironment(Func<string, string?>? readVariable = null)
    {
        var getVar = readVariable ?? Environment.GetEnvironmentVariable;
        foreach (var variable in RedirectingEnvironmentVariables)
        {
            if (!string.IsNullOrWhiteSpace(getVar(variable)))
            {
                throw new InvalidOperationException(
                    $"M0-04 requires clearing PostgreSQL environment variable '{variable}' to prevent redirection.");
            }
        }
    }

    private static bool IsApprovedLocalEndpoint(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)
            || host.IndexOfAny([',', '/', '\\', ':', ' ']) >= 0
            || host is not ("127.0.0.1" or "localhost"))
        {
            return false;
        }

        if (string.Equals(host, "127.0.0.1", StringComparison.Ordinal))
        {
            return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
        }

        try
        {
            var addresses = Dns.GetHostAddresses("localhost");
            return addresses.Length > 0 && addresses.All(IPAddress.IsLoopback);
        }
        catch
        {
            return false;
        }
    }

    private static void ValidateNoDuplicateOrForbiddenKeys(string raw)
    {
        var seenRawKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenSlots = new HashSet<string>(StringComparer.Ordinal);

        var i = 0;
        var len = raw.Length;
        while (i < len)
        {
            while (i < len && (char.IsWhiteSpace(raw[i]) || raw[i] == ';'))
                i++;
            if (i >= len)
                break;

            var keyStart = i;
            while (i < len && raw[i] != '=' && raw[i] != ';')
                i++;
            if (i >= len || raw[i] != '=')
                throw new InvalidOperationException("M0-04 connection configuration is malformed.");

            var key = raw[keyStart..i].Trim();
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("M0-04 connection configuration is malformed.");

            i++; // skip '='
            while (i < len && char.IsWhiteSpace(raw[i]))
                i++;

            if (i < len && raw[i] is '"' or '\'')
            {
                var quote = raw[i++];
                var closed = false;
                while (i < len)
                {
                    if (raw[i] == quote)
                    {
                        if (i + 1 < len && raw[i + 1] == quote)
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        closed = true;
                        break;
                    }

                    i++;
                }

                if (!closed)
                    throw new InvalidOperationException("M0-04 connection configuration is malformed.");

                while (i < len && char.IsWhiteSpace(raw[i]))
                    i++;
                if (i < len && raw[i] != ';')
                    throw new InvalidOperationException("M0-04 connection configuration is malformed.");
                if (i < len && raw[i] == ';')
                    i++;
            }
            else
            {
                while (i < len && raw[i] != ';')
                    i++;
                if (i < len && raw[i] == ';')
                    i++;
            }

            var compactKey = new string(key.Where(c => !char.IsWhiteSpace(c) && c != '_').ToArray()).ToLowerInvariant();
            if (!seenRawKeys.Add(compactKey))
                throw new InvalidOperationException("M0-04 connection configuration contains duplicate keys.");

            var slot = compactKey switch
            {
                "host" or "server" or "datasource" => "host",
                "port" => "port",
                "database" or "initialcatalog" or "db" => "database",
                "username" or "userid" or "uid" or "user" => "username",
                "password" or "pwd" => "password",
                _ => compactKey
            };

            if (!seenSlots.Add(slot))
                throw new InvalidOperationException("M0-04 connection configuration contains conflicting target keys.");

            if (compactKey is "initialcatalog" or "db")
                throw new InvalidOperationException("M0-04 connection configuration uses an unapproved database alias.");

            if (slot is "searchpath" or "options" or "targetsessionattributes" or "loadbalancehosts"
                or "hostrecheckseconds" or "service" or "passfile" or "hostaddr")
            {
                throw new InvalidOperationException("M0-04 connection configuration contains a forbidden redirection or session override.");
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid;connection;string")]
    [InlineData("postgres://user:pass@127.0.0.1:5432/buildzync_m004_fresh_20261128")]
    [InlineData("postgresql://user:pass@127.0.0.1:5432/buildzync_dev")]
    [InlineData("Host=remote.example;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test")]
    [InlineData("Host=127.0.0.1,remote.example;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Server=remote.example;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5433;Database=buildzync_m004_fresh_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Port=5433;Database=buildzync_m004_fresh_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Database=buildzync_dev;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Initial Catalog=buildzync_dev;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Initial Catalog=buildzync_m004_fresh_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_migration_acceptance_20261125_4d9c6a;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m002_pgvector_sandbox;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_dev;Username=test;Password=synthetic-secret")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_dev3_local;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_migration_test;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m0_fresh_test;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=postgres;Username=test;Password=synthetic-secret")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=template0;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=template1;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Search Path=other")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Options=-c search_path=other")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Target Session Attributes=read-write")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test;Load Balance Hosts=true")]
    public void Guard_rejects_unapproved_or_ambiguous_targets(string? raw)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ValidateTarget(raw));
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic-secret", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Host=remote.example;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=test")]
    [InlineData("Host=127.0.0.1,remote.example;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5433;Database=buildzync_m004_upgrade_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_upgrade_20261128;Database=postgres;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_migration_acceptance_20261125_4d9c6a;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_dev;Username=test;Password=synthetic-secret")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_dev3_local;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_migration_test;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m0_fresh_test;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=postgres;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=template0;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=template1;Username=test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=test;Search Path=other")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=test;Options=-c search_path=other")]
    public void Upgrade_guard_rejects_unapproved_or_ambiguous_targets(string? raw)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ValidateTarget(raw, UpgradeDatabaseName));
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic-secret", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public void Guard_accepts_only_the_named_loopback_target(string host)
    {
        var freshTarget = ValidateTarget($"Host={host};Port=5432;Database={DatabaseName};Username=m004_test");
        Assert.Equal(DatabaseName, freshTarget.Database);

        var upgradeTarget = ValidateTarget($"Host={host};Port=5432;Database={UpgradeDatabaseName};Username=m004_test", UpgradeDatabaseName);
        Assert.Equal(UpgradeDatabaseName, upgradeTarget.Database);
    }

    [Fact]
    public void Current_model_and_migrations_match_expected_m004_counts()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new BuildZyncDbContext(options);

        var migrations = db.Database.GetMigrations().ToArray();
        Assert.Equal(ExpectedMigrationCount, migrations.Length);
        Assert.Equal(BaselineUpgradeMigrationId, migrations[BaselineUpgradeMigrationCount - 1]);

        var expectedColumns = ExtractExpectedModelColumns(db);
        var expectedTables = expectedColumns.Keys.Select(key => key.Table).Distinct().ToArray();
        var modelForeignKeyCount = db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .SelectMany(entity => entity.GetForeignKeys())
            .Count();

        Assert.Equal(ExpectedTableCount, expectedTables.Length);
        Assert.Equal(ExpectedForeignKeyCount, modelForeignKeyCount);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [M004ApprovedPostgresFact]
    public async Task Fresh_migration_schema_constraints_and_repeat_are_verified()
    {
        // A missing/wrong approval marker never enters this test. Connection details are never logged.
        EnsureNoRedirectingPostgresEnvironment();
        Assert.Equal(DatabaseName, Environment.GetEnvironmentVariable(ApprovalVariable));
        var target = ValidateTarget(Environment.GetEnvironmentVariable(ConnectionVariable), DatabaseName);
        await using var connection = new NpgsqlConnection(target.ConnectionString);
        await connection.OpenAsync();

        await using (var identity = new NpgsqlCommand(
            "SELECT current_database(), current_setting('server_version_num')::integer, current_schema()", connection))
        await using (var reader = await identity.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(DatabaseName, reader.GetString(0));
            Assert.InRange(reader.GetInt32(1), MinimumPostgres18Version, MaximumPostgres18Version);
            Assert.Equal("public", reader.GetString(2));
        }

        // pg_catalog/information_schema, public itself and built-in plpgsql are the
        // permitted pristine baseline. Any user object/extension prevents writes.
        var unexpectedObjects = await ReadUnexpectedCatalogObjects(connection);
        M004FreshDatabaseGuard.EnsurePristine(unexpectedObjects);

        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql(target.ConnectionString, npgsql => npgsql.UseVector()).Options;
        await using var db = new BuildZyncDbContext(options);
        var expected = db.Database.GetMigrations().ToArray();
        Assert.Equal(ExpectedMigrationCount, expected.Length);
        var expectedColumns = ExtractExpectedModelColumns(db);
        var expectedTables = expectedColumns.Keys.Select(key => key.Table).Distinct()
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Assert.Equal(ExpectedTableCount, expectedTables.Length);
        Assert.Equal(ExpectedForeignKeyCount, db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .SelectMany(entity => entity.GetForeignKeys()).Count());
        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
        try
        {
            await M004FreshDatabaseGuard.RunOnlyIfPristineAsync(
                unexpectedObjects,
                () => db.Database.MigrateAsync());
        }
        catch (Exception migrationFailure)
        {
            string[]? appliedAfterFailure = null;
            try { appliedAfterFailure = (await db.Database.GetAppliedMigrationsAsync()).ToArray(); }
            catch { /* History is unknown; do not report it as empty. */ }

            throw M004MigrationFailureException.FromObservedFailure(
                migrationFailure, DatabaseName, appliedAfterFailure, expected);
        }

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(expected, applied);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(expected.Length, await ScalarInt(connection,
            "SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Equal(ExpectedTableCount, await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_tables WHERE schemaname='public' AND tablename <> '__EFMigrationsHistory'"));

        // Catalog checks use actual PostgreSQL objects, beyond EF model/snapshot counts.
        Assert.True(await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='public' AND c.contype='p'") >= ExpectedTableCount);
        Assert.Equal(ExpectedForeignKeyCount, await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='public' AND c.contype='f'"));
        Assert.True(await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_indexes WHERE schemaname='public' AND indexname NOT LIKE 'PK_%'") > 0);
        Assert.Equal(1, await ScalarInt(connection,
            "SELECT count(*) FROM information_schema.columns WHERE table_schema='public' AND table_name='users' AND column_name='email' AND is_nullable='NO'"));
        Assert.Equal(1, await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_indexes WHERE schemaname='public' AND tablename='users' AND indexdef LIKE 'CREATE UNIQUE INDEX%email%'"));
        await AssertLiveCatalogParity(connection, expectedColumns, ExpectedMigrationCount, ExpectedForeignKeyCount);

        // Constraint behavior is rolled back. SQLSTATE, rather than any exception, is asserted.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            const string valid = "INSERT INTO users (id,full_name,email,phone,account_category,account_state,registered_at) VALUES (@id,'M004 Test',@email,'000','Owner','Active',CURRENT_TIMESTAMP)";
            await InsertUser(connection, tx, valid, "m004_acceptance_user", "m004_acceptance@example.invalid");
            await ExpectSqlState(connection, tx, valid, "m004_acceptance_user", "m004_other@example.invalid", PostgresErrorCodes.UniqueViolation);
            await ExpectSqlState(connection, tx, valid, "m004_acceptance_other", "m004_acceptance@example.invalid", PostgresErrorCodes.UniqueViolation);
            await ExpectSqlState(connection, tx,
                "INSERT INTO users (id,full_name,email,phone,account_category,account_state,registered_at,organisation_id) VALUES (@id,'M004 Test',@email,'000','Owner','Active',CURRENT_TIMESTAMP,'missing_m004_org')",
                "m004_bad_fk", "m004_fk@example.invalid", PostgresErrorCodes.ForeignKeyViolation);
            await ExpectSqlState(connection, tx,
                "INSERT INTO users (id,full_name,email,phone,account_category,account_state,registered_at) VALUES (@id,NULL,@email,'000','Owner','Active',CURRENT_TIMESTAMP)",
                "m004_bad_null", "m004_null@example.invalid", PostgresErrorCodes.NotNullViolation);
            await tx.RollbackAsync();
        }

        var beforeRepeat = await ScalarInt(connection,
            "SELECT count(*) FROM public.\"__EFMigrationsHistory\"");
        await db.Database.MigrateAsync();
        Assert.Equal(beforeRepeat, await ScalarInt(connection,
            "SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(0, await ScalarInt(connection, "SELECT count(*) FROM users"));

        await using var apiFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", target.ConnectionString);
            });
        using var apiClient = apiFactory.CreateClient();
        var healthResponse = await apiClient.GetAsync("/health/db");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        Assert.Contains("healthy", await healthResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [M004ApprovedPostgresFact]
    public async Task Existing_migrated_schema_matches_model_tables_columns_and_nullability()
    {
        EnsureNoRedirectingPostgresEnvironment();
        Assert.Equal(DatabaseName, Environment.GetEnvironmentVariable(ApprovalVariable));
        var target = ValidateTarget(Environment.GetEnvironmentVariable(ConnectionVariable), DatabaseName);
        await using var connection = new NpgsqlConnection(target.ConnectionString);
        await connection.OpenAsync();
        await using var db = new BuildZyncDbContext(
            new DbContextOptionsBuilder<BuildZyncDbContext>().UseNpgsql(target.ConnectionString, npgsql => npgsql.UseVector()).Options);

        await using (var identity = new NpgsqlCommand(
            "SELECT current_database(), current_setting('server_version_num')::integer", connection))
        await using (var reader = await identity.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(DatabaseName, reader.GetString(0));
            Assert.InRange(reader.GetInt32(1), MinimumPostgres18Version, MaximumPostgres18Version);
        }

        var expected = ExtractExpectedModelColumns(db);
        Assert.Equal(ExpectedTableCount, expected.Keys.Select(key => key.Table).Distinct().Count());
        await AssertLiveCatalogParity(connection, expected, ExpectedMigrationCount, ExpectedForeignKeyCount);
    }

    [M004UpgradeApprovedPostgresFact]
    public async Task Upgrade_from_migration_17_preserves_baseline_and_reaches_migration_19_parity()
    {
        EnsureNoRedirectingPostgresEnvironment();
        Assert.Equal(UpgradeDatabaseName, Environment.GetEnvironmentVariable(UpgradeApprovalVariable));
        var target = ValidateTarget(Environment.GetEnvironmentVariable(UpgradeConnectionVariable), UpgradeDatabaseName);
        await using var connection = new NpgsqlConnection(target.ConnectionString);
        await connection.OpenAsync();

        await using (var identity = new NpgsqlCommand(
            "SELECT current_database(), current_setting('server_version_num')::integer, current_schema()", connection))
        await using (var reader = await identity.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(UpgradeDatabaseName, reader.GetString(0));
            Assert.InRange(reader.GetInt32(1), MinimumPostgres18Version, MaximumPostgres18Version);
            Assert.Equal("public", reader.GetString(2));
        }

        var unexpectedObjects = await ReadUnexpectedCatalogObjects(connection);
        M004FreshDatabaseGuard.EnsurePristine(unexpectedObjects);

        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql(target.ConnectionString, npgsql => npgsql.UseVector()).Options;
        await using var db = new BuildZyncDbContext(options);
        var migrations = db.Database.GetMigrations().ToArray();
        Assert.Equal(ExpectedMigrationCount, migrations.Length);
        Assert.Equal(BaselineUpgradeMigrationId, migrations[BaselineUpgradeMigrationCount - 1]);
        var expectedColumns = ExtractExpectedModelColumns(db);
        Assert.Equal(ExpectedTableCount, expectedColumns.Keys.Select(key => key.Table).Distinct().Count());

        var migrator = db.GetService<IMigrator>();
        await M004FreshDatabaseGuard.RunOnlyIfPristineAsync(
            unexpectedObjects,
            () => migrator.MigrateAsync(BaselineUpgradeMigrationId));

        var baselineApplied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(BaselineUpgradeMigrationCount, baselineApplied.Length);
        Assert.Equal(migrations.Take(BaselineUpgradeMigrationCount), baselineApplied);
        Assert.Equal(BaselineUpgradeMigrationCount, await ScalarInt(connection,
            "SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Equal(BaselineUpgradeTableCount, await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_tables WHERE schemaname='public' AND tablename <> '__EFMigrationsHistory'"));
        Assert.Equal(BaselineUpgradeForeignKeyCount, await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='public' AND c.contype='f'"));

        const string upgradeSeedSql =
            "INSERT INTO users (id,full_name,email,phone,account_category,account_state,registered_at) " +
            "VALUES ('m004_upgrade_sentinel','M004 Upgrade Sentinel','m004_upgrade@example.invalid','000','Owner','Active',CURRENT_TIMESTAMP)";
        await using (var insert = new NpgsqlCommand(upgradeSeedSql, connection))
            await insert.ExecuteNonQueryAsync();

        await db.Database.MigrateAsync();

        var upgradedApplied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(migrations, upgradedApplied);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        await AssertLiveCatalogParity(connection, expectedColumns, ExpectedMigrationCount, ExpectedForeignKeyCount);
        Assert.Equal(1, await ScalarInt(connection,
            "SELECT count(*) FROM users WHERE id = 'm004_upgrade_sentinel' AND email = 'm004_upgrade@example.invalid'"));

        await db.Database.MigrateAsync();
        Assert.Equal(ExpectedMigrationCount, await ScalarInt(connection,
            "SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
    }

    private static Dictionary<(string Table, string Column), bool> ExtractExpectedModelColumns(BuildZyncDbContext db) =>
        db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .Where(entity => entity.GetTableName() is not null)
            .SelectMany(entity =>
            {
                var table = entity.GetTableName()!;
                var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
                return entity.GetProperties().Select(property => (
                    Table: table,
                    Column: property.GetColumnName(store)
                        ?? throw new InvalidOperationException("Mapped column name is missing."),
                    Nullable: property.IsNullable));
            })
            .GroupBy(column => (column.Table, column.Column))
            .ToDictionary(group => group.Key, group => group.All(column => column.Nullable));

    private static async Task AssertLiveCatalogParity(
        NpgsqlConnection connection,
        Dictionary<(string Table, string Column), bool> expected,
        int expectedMigrationCount,
        int expectedForeignKeyCount)
    {
        var expectedTables = expected.Keys.Select(key => key.Table).Distinct()
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();

        var actual = new Dictionary<(string Table, string Column), bool>();
        await using (var command = new NpgsqlCommand(
            "SELECT table_name, column_name, is_nullable FROM information_schema.columns " +
            "WHERE table_schema='public' AND table_name <> '__EFMigrationsHistory'", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                actual.Add((reader.GetString(0), reader.GetString(1)), reader.GetString(2) == "YES");
        }

        var actualTables = actual.Keys.Select(key => key.Table).Distinct()
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedTables, actualTables);
        Assert.Equal(
            expected.Keys.OrderBy(key => key.Table).ThenBy(key => key.Column),
            actual.Keys.OrderBy(key => key.Table).ThenBy(key => key.Column));
        foreach (var (key, nullable) in expected)
            Assert.Equal(nullable, actual[key]);

        Assert.Equal(expectedMigrationCount, await ScalarInt(connection,
            "SELECT count(*) FROM public.\"__EFMigrationsHistory\""));
        Assert.Equal(expectedForeignKeyCount, await ScalarInt(connection,
            "SELECT count(*) FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='public' AND c.contype='f'"));
    }

    private static async Task<int> ScalarInt(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<IReadOnlyList<M004CatalogObject>> ReadUnexpectedCatalogObjects(
        NpgsqlConnection connection)
    {
        var objects = new List<M004CatalogObject>();
        await using var command = new NpgsqlCommand(FreshCatalogSql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            objects.Add(new M004CatalogObject(reader.GetString(0), reader.GetString(1)));
        return objects;
    }

    private static async Task InsertUser(NpgsqlConnection connection, NpgsqlTransaction tx,
        string sql, string id, string email)
    {
        await using var command = new NpgsqlCommand(sql, connection, tx);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("email", email);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExpectSqlState(NpgsqlConnection connection, NpgsqlTransaction tx,
        string sql, string id, string email, string sqlState)
    {
        await using (var save = new NpgsqlCommand("SAVEPOINT m004_case", connection, tx))
            await save.ExecuteNonQueryAsync();
        var ex = await Assert.ThrowsAsync<PostgresException>(
            () => InsertUser(connection, tx, sql, id, email));
        Assert.Equal(sqlState, ex.SqlState);
        await using var rollback = new NpgsqlCommand("ROLLBACK TO SAVEPOINT m004_case", connection, tx);
        await rollback.ExecuteNonQueryAsync();
    }
}

public sealed record M004CatalogObject(string Category, string Identity);

/// <summary>Pure decision gate shared by production preflight and database-free tests.</summary>
public static class M004FreshDatabaseGuard
{
    public static IReadOnlyList<M004CatalogObject> FindUnexpected(
        IEnumerable<M004CatalogObject> objects) =>
        objects.Where(item => !(item.Category == "extension" && item.Identity == "plpgsql"))
            .OrderBy(item => item.Category, StringComparer.Ordinal)
            .ThenBy(item => item.Identity, StringComparer.Ordinal)
            .ToArray();

    public static void EnsurePristine(IEnumerable<M004CatalogObject> objects)
    {
        var unexpected = FindUnexpected(objects);
        if (unexpected.Count == 0)
            return;

        var summary = string.Join(", ", unexpected
            .Take(10)
            .Select(item => $"{item.Category}:{item.Identity}"));
        var remainder = unexpected.Count > 10 ? $"; and {unexpected.Count - 10} more" : string.Empty;
        throw new InvalidOperationException(
            $"Fresh migration refused: unexpected database objects found ({summary}{remainder}). " +
            "Do not clean or retry this target; preserve it for manual review and authorize a new isolated database if needed.");
    }

    public static async Task RunOnlyIfPristineAsync(
        IEnumerable<M004CatalogObject> objects,
        Func<Task> migration)
    {
        ArgumentNullException.ThrowIfNull(migration);
        EnsurePristine(objects);
        await migration();
    }
}

[Trait("Stakeholder", "Governance")]
public sealed class M004MigrationFailureException : Exception
{
    public M004MigrationFailureException(
        string state, string database, string lastApplied, string failedMigration, string failureType)
        : base($"{state}. Database '{database}'; last successfully applied migration: '{lastApplied}'; " +
               $"migration requiring review: '{failedMigration}'; failure type: {failureType}. " +
               "Stop execution, preserve the database, inspect migration history/catalogs read-only, and request review.")
    {
        State = state;
        Database = database;
        LastApplied = lastApplied;
        FailedMigration = failedMigration;
        FailureType = failureType;
    }

    public string State { get; }
    public string Database { get; }
    public string LastApplied { get; }
    public string FailedMigration { get; }
    public string FailureType { get; }

    public static M004MigrationFailureException FromObservedFailure(
        Exception failure,
        string database,
        IReadOnlyList<string>? appliedMigrations,
        IReadOnlyList<string> expectedMigrations)
    {
        ArgumentNullException.ThrowIfNull(failure);
        var state = appliedMigrations is null
            ? "MIGRATION_STATE_UNKNOWN - MANUAL REVIEW REQUIRED"
            : appliedMigrations.Count > 0
                ? "PARTIALLY_APPLIED - MANUAL REVIEW REQUIRED"
                : "MIGRATION_FAILED - MANUAL REVIEW REQUIRED";
        var lastApplied = appliedMigrations?.LastOrDefault() ?? "(could not determine)";
        var failedMigration = appliedMigrations is null
            ? "(could not determine)"
            : expectedMigrations.FirstOrDefault(id => !appliedMigrations.Contains(id))
                ?? "(not identifiable from migration history)";
        return new M004MigrationFailureException(
            state, database, lastApplied, failedMigration, failure.GetType().Name);
    }
}

[Collection("M004 offline fresh database guard")]
[Trait("Stakeholder", "Governance")]
public sealed class M004FreshDatabaseGuardTests
{
    [Fact]
    public void Approved_pristine_baseline_is_accepted()
    {
        var objects = new[]
        {
            new M004CatalogObject("extension", "plpgsql")
        };

        Assert.Empty(M004FreshDatabaseGuard.FindUnexpected(objects));
        M004FreshDatabaseGuard.EnsurePristine(objects);
    }

    [Theory]
    [InlineData("table", "old_table")]
    [InlineData("view", "old_view")]
    [InlineData("materialized view", "old_materialized_view")]
    [InlineData("sequence", "old_sequence")]
    [InlineData("foreign table", "old_foreign_table")]
    [InlineData("function", "old_function")]
    [InlineData("procedure", "old_procedure")]
    [InlineData("type", "old_type")]
    [InlineData("domain", "old_domain")]
    [InlineData("extension", "vector")]
    [InlineData("schema", "tenant_data")]
    [InlineData("schema", "pg_toast_custom")]
    [InlineData("table", "__EFMigrationsHistory")]
    [InlineData("operator", "old_operator")]
    [InlineData("collation", "old_collation")]
    [InlineData("conversion", "old_conversion")]
    [InlineData("operator class", "old_opclass")]
    [InlineData("operator family", "old_opfamily")]
    [InlineData("text search parser", "old_parser")]
    [InlineData("text search dictionary", "old_dictionary")]
    [InlineData("text search template", "old_template")]
    [InlineData("text search configuration", "old_configuration")]
    [InlineData("large object", "424242")]
    [InlineData("publication", "old_publication")]
    [InlineData("replication origin", "old_origin")]
    [InlineData("subscription", "old_subscription")]
    [InlineData("foreign data wrapper", "old_fdw")]
    [InlineData("foreign server", "old_server")]
    public void Unexpected_catalog_object_is_rejected(string category, string identity)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => M004FreshDatabaseGuard.EnsurePristine([new(category, identity)]));

        Assert.Contains(category, ex.Message, StringComparison.Ordinal);
        Assert.Contains(identity, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Multiple_objects_are_reported_and_migration_is_not_called()
    {
        var migrationCalled = false;
        var objects = new[]
        {
            new M004CatalogObject("view", "view_a"),
            new M004CatalogObject("extension", "vector"),
            new M004CatalogObject("schema", "private_data")
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            M004FreshDatabaseGuard.RunOnlyIfPristineAsync(objects, () =>
            {
                migrationCalled = true;
                return Task.CompletedTask;
            }));

        Assert.False(migrationCalled);
        Assert.Contains("extension:vector", ex.Message, StringComparison.Ordinal);
        Assert.Contains("schema:private_data", ex.Message, StringComparison.Ordinal);
        Assert.Contains("view:view_a", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pristine_catalog_allows_migration_callback()
    {
        var migrationCalled = false;
        await M004FreshDatabaseGuard.RunOnlyIfPristineAsync(
            [new("extension", "plpgsql")],
            () =>
            {
                migrationCalled = true;
                return Task.CompletedTask;
            });

        Assert.True(migrationCalled);
    }

    [Fact]
    public void Target_identity_still_rejects_the_protected_vector_database()
    {
        Assert.Throws<InvalidOperationException>(() =>
            M004MigrationAcceptanceTests.ValidateTarget(
                "Host=127.0.0.1;Port=5432;Database=buildzync_m002_pgvector_sandbox;Username=test"));
    }

    [Fact]
    public void Partial_failure_record_contains_safe_state_without_connection_details()
    {
        var failure = M004MigrationFailureException.FromObservedFailure(
            new InvalidOperationException("Password=synthetic-secret"),
            M004MigrationAcceptanceTests.DatabaseName,
            ["20261119093531_InitialIdentityOrganisationProject", "20261120024608_AddPortfolioItemsAndServiceCategories"],
            ["20261119093531_InitialIdentityOrganisationProject", "20261120024608_AddPortfolioItemsAndServiceCategories", "20261124062256_AddOidcLoginAttempts"]);

        Assert.Contains("PARTIALLY_APPLIED", failure.Message, StringComparison.Ordinal);
        Assert.Contains("20261120024608_AddPortfolioItemsAndServiceCategories", failure.Message, StringComparison.Ordinal);
        Assert.Contains("20261124062256_AddOidcLoginAttempts", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-secret", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Failure_state_is_not_reported_as_partial_when_history_is_empty_or_unavailable()
    {
        var noneApplied = M004MigrationFailureException.FromObservedFailure(
            new InvalidOperationException(), M004MigrationAcceptanceTests.DatabaseName, [], ["migration_1"]);
        var unknown = M004MigrationFailureException.FromObservedFailure(
            new InvalidOperationException(), M004MigrationAcceptanceTests.DatabaseName, null, ["migration_1"]);

        Assert.StartsWith("MIGRATION_FAILED", noneApplied.State, StringComparison.Ordinal);
        Assert.StartsWith("MIGRATION_STATE_UNKNOWN", unknown.State, StringComparison.Ordinal);
        Assert.DoesNotContain("PARTIALLY_APPLIED", unknown.State, StringComparison.Ordinal);
    }

    [Fact]
    public void Redirecting_pg_environment_variables_are_rejected_without_process_mutation()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            M004MigrationAcceptanceTests.EnsureNoRedirectingPostgresEnvironment(
                name => name == "PGDATABASE" ? "buildzync_dev" : null));

        Assert.Contains("PGDATABASE", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("buildzync_dev", ex.Message, StringComparison.Ordinal);
    }
}

[AttributeUsage(AttributeTargets.Method)]
[Trait("Stakeholder", "Governance")]
public sealed class M004ApprovedPostgresFactAttribute : FactAttribute
{
    public M004ApprovedPostgresFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(M004MigrationAcceptanceTests.ApprovalVariable)
                != M004MigrationAcceptanceTests.DatabaseName
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
                M004MigrationAcceptanceTests.ConnectionVariable)))
        {
            Skip = "M0-04 live migration requires explicit authorization and an exact-name disposable connection.";
        }
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class M004UpgradeApprovedPostgresFactAttribute : FactAttribute
{
    public M004UpgradeApprovedPostgresFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(M004MigrationAcceptanceTests.UpgradeApprovalVariable)
                != M004MigrationAcceptanceTests.UpgradeDatabaseName
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
                M004MigrationAcceptanceTests.UpgradeConnectionVariable)))
        {
            Skip = "M0-04 live upgrade rehearsal requires explicit authorization and an exact-name disposable connection.";
        }
    }
}
