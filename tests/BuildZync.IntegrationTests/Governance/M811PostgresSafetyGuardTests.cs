using System.Reflection;
using Xunit;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Offline regression suite proving all M8-11 live PostgreSQL targets fail closed,
/// block protected databases (including buildzync_dev, buildzync_migration_test,
/// M0-04, and M8-05 evidence databases), block redirection/duplicates, never disclose
/// secrets, and visibly skip placeholder or unapproved live tests.
/// Never connects to PostgreSQL or external services.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M811PostgresSafetyGuardTests
{
    private const string SentinelSecret = "sentinel-m811-secret-do-not-disclose";

    [Theory]
    [InlineData("postgres")]
    [InlineData("template0")]
    [InlineData("template1")]
    [InlineData("buildzync_dev")]
    [InlineData("buildzync_dev3_local")]
    [InlineData("buildzync_migration_test")]
    [InlineData("buildzync_m0_fresh_test")]
    [InlineData("buildzync_m0_pg18_vector_sandbox")]
    [InlineData("buildzync_m1_d02_verify_20261122")]
    [InlineData("buildzync_m002_pgvector_sandbox")]
    [InlineData("buildzync_model_check")]
    [InlineData("buildzync_m004_migration_acceptance_20261125_4d9c6a")]
    [InlineData("buildzync_m004_fresh_20261128")]
    [InlineData("buildzync_m004_upgrade_20261128")]
    [InlineData("buildzync_m805_restore_20261129")]
    public void Shared_guard_rejects_every_protected_database_even_if_listed(string protectedDb)
    {
        var rule = new PostgresTargetRule("GuardTest", [protectedDb], RequireApprovalMatch: true);
        var conn = $"Host=127.0.0.1;Port=5432;Database={protectedDb};Username=app_test;Password={SentinelSecret}";

        var ex = Assert.Throws<InvalidOperationException>(() =>
            PostgresTestTargetGuard.RequireApprovedTarget(rule, conn, protectedDb, _ => null));

        Assert.Contains("protected database", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SentinelSecret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("postgres://u:sentinel-m811-secret-do-not-disclose@127.0.0.1:5432/buildzync_m811_live_e2e_20261129")]
    [InlineData("postgresql://u:sentinel-m811-secret-do-not-disclose@127.0.0.1:5432/buildzync_m811_live_e2e_20261129")]
    [InlineData("Host=remote.example;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1,remote.example;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Server=remote.example;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5433;Database=buildzync_m811_live_e2e_20261129;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Port=5433;Database=buildzync_m811_live_e2e_20261129;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Database=buildzync_dev;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Initial Catalog=buildzync_dev;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Initial Catalog=buildzync_m811_live_e2e_20261129;Username=u;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;Search Path=other;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;Options=-c search_path=other;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;Target Session Attributes=read-write;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;Load Balance Hosts=true;Password=sentinel-m811-secret-do-not-disclose")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u;HostAddr=10.0.0.5;Password=sentinel-m811-secret-do-not-disclose")]
    public void Shared_guard_rejects_redirection_duplicates_aliases_and_redacts_secrets(string conn)
    {
        var rule = new PostgresTargetRule("GuardTest", ["buildzync_m811_live_e2e_20261129"], RequireApprovalMatch: true);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            PostgresTestTargetGuard.RequireApprovedTarget(rule, conn, "buildzync_m811_live_e2e_20261129", _ => null));

        Assert.DoesNotContain(SentinelSecret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("PGHOST")]
    [InlineData("PGHOSTADDR")]
    [InlineData("PGPORT")]
    [InlineData("PGDATABASE")]
    [InlineData("PGUSER")]
    [InlineData("PGSERVICE")]
    [InlineData("PGSERVICEFILE")]
    [InlineData("PGOPTIONS")]
    [InlineData("PGPASSFILE")]
    public void Shared_guard_rejects_postgres_environment_redirection(string envVar)
    {
        var rule = new PostgresTargetRule("GuardTest", ["buildzync_m811_live_e2e_20261129"], RequireApprovalMatch: true);
        var conn = "Host=127.0.0.1;Port=5432;Database=buildzync_m811_live_e2e_20261129;Username=u";

        var ex = Assert.Throws<InvalidOperationException>(() =>
            PostgresTestTargetGuard.RequireApprovedTarget(
                rule,
                conn,
                "buildzync_m811_live_e2e_20261129",
                name => name == envVar ? "redirected_value" : null));

        Assert.Contains(envVar, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void M1_oidc_environment_requires_matching_approval_and_protects_dev_and_m004_dbs()
    {
        string ValidConn(string db) => $"Host=127.0.0.1;Port=5432;Database={db};Username=m1_test;Password={SentinelSecret}";

        Assert.False(PostgresOidcAttemptPersistenceAcceptanceTests.IsDatabaseTestingAuthorized(_ => null));
        Assert.False(PostgresOidcAttemptPersistenceAcceptanceTests.IsDatabaseTestingAuthorized(name => name switch
        {
            PostgresOidcAttemptPersistenceAcceptanceTests.EnvVarName => ValidConn("buildzync_m1_auth_test"),
            _ => null
        }));
        Assert.False(PostgresOidcAttemptPersistenceAcceptanceTests.IsDatabaseTestingAuthorized(name => name switch
        {
            PostgresOidcAttemptPersistenceAcceptanceTests.EnvVarName => ValidConn("buildzync_m1_auth_test"),
            PostgresOidcAttemptPersistenceAcceptanceTests.ApprovalVariable => "BUILDZYNC_M1_AUTH_TEST",
            _ => null
        }));

        foreach (var badDb in new[] { "buildzync_dev", "buildzync_m004_fresh_20261128", "buildzync_m805_restore_20261129", "postgres" })
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                PostgresOidcAttemptPersistenceAcceptanceTests.ValidateAndAuthorizeEnvironment(name => name switch
                {
                    PostgresOidcAttemptPersistenceAcceptanceTests.EnvVarName => ValidConn(badDb),
                    PostgresOidcAttemptPersistenceAcceptanceTests.ApprovalVariable => badDb,
                    _ => null
                }));
            Assert.DoesNotContain(SentinelSecret, ex.Message, StringComparison.Ordinal);
        }

        Assert.True(PostgresOidcAttemptPersistenceAcceptanceTests.IsDatabaseTestingAuthorized(name => name switch
        {
            PostgresOidcAttemptPersistenceAcceptanceTests.EnvVarName => ValidConn("buildzync_m1_auth_test"),
            PostgresOidcAttemptPersistenceAcceptanceTests.ApprovalVariable => "buildzync_m1_auth_test",
            _ => null
        }));
    }

    [Fact]
    public void M102_session_guard_supports_pg18_baseline_and_enforces_role_and_duplicates()
    {
        Assert.Equal(180000, M102SessionPostgresAcceptanceTests.MinimumPostgresVersionNum);
        Assert.Equal("buildzync_m102_test", M102SessionPostgresAcceptanceTests.RequiredRole);

        var ok = M102SessionPostgresAcceptanceTests.ValidateAuthorizedTarget(
            $"Host=127.0.0.1;Port=5432;Database={M102SessionPostgresAcceptanceTests.DatabaseName};Username=buildzync_m102_test;Password={SentinelSecret}",
            M102SessionPostgresAcceptanceTests.DatabaseName);
        Assert.Equal(M102SessionPostgresAcceptanceTests.DatabaseName, ok.Database);

        var dupEx = Assert.Throws<InvalidOperationException>(() =>
            M102SessionPostgresAcceptanceTests.ValidateTarget(
                $"Host=127.0.0.1;Port=5432;Database={M102SessionPostgresAcceptanceTests.DatabaseName};Database=buildzync_dev;Username=buildzync_m102_test;Password={SentinelSecret}"));
        Assert.DoesNotContain(SentinelSecret, dupEx.Message, StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() =>
            M102SessionPostgresAcceptanceTests.ValidateTarget(
                $"Host=127.0.0.1;Port=5432;Database={M102SessionPostgresAcceptanceTests.DatabaseName};Username=buildzync_app;Password={SentinelSecret}"));
    }

    [Fact]
    public void Reset_e2e_suite_requires_explicit_approval_and_blocks_migration_test_and_unexpected_objects()
    {
        Assert.Equal(
            TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName,
            TenderAgreementAdminEndToEndAcceptanceTests.AuthorizedDatabaseName);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TenderAgreementAdminEndToEndAcceptanceTests.EnvVarName))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TenderAgreementAdminEndToEndAcceptanceTests.ApprovalVariable)))
        {
            var attr = new Dev1ResetE2eFactAttribute();
            Assert.Contains("NOT_RUN", attr.Skip, StringComparison.Ordinal);
        }

        Assert.Throws<InvalidOperationException>(() =>
            TenderAgreementAdminEndToEndAcceptanceTests.ValidateAuthorizedResetTarget(
                $"Host=127.0.0.1;Port=5432;Database={TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName};Username=u",
                TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName,
                authorizedDatabase: "",
                _ => null));

        Assert.Throws<InvalidOperationException>(() =>
            TenderAgreementAdminEndToEndAcceptanceTests.ValidateAuthorizedResetTarget(
                $"Host=127.0.0.1;Port=5432;Database={TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName};Username=u",
                null,
                readEnv: _ => null));

        foreach (var protectedDb in new[] { "buildzync_dev", "buildzync_migration_test", "buildzync_m004_fresh_20261128", "buildzync_m805_restore_20261129" })
        {
            Assert.Throws<InvalidOperationException>(() =>
                TenderAgreementAdminEndToEndAcceptanceTests.ValidateAuthorizedResetTarget(
                    $"Host=127.0.0.1;Port=5432;Database={protectedDb};Username=u",
                    protectedDb,
                    authorizedDatabase: protectedDb,
                    _ => null));
        }

        var approvedReset = TenderAgreementAdminEndToEndAcceptanceTests.ValidateAuthorizedResetTarget(
            $"Host=127.0.0.1;Port=5432;Database={TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName};Username=u",
            TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName,
            authorizedDatabase: TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName,
            _ => null);
        Assert.Equal(TenderAgreementAdminEndToEndAcceptanceTests.ProposedResetDatabaseName, approvedReset.Database);

        // Catalog safety check before reset
        var efTables = new HashSet<string>(StringComparer.Ordinal) { "users", "projects" };
        TenderAgreementAdminEndToEndAcceptanceTests.EnsureSafeCatalogForReset(
            [("extension", "plpgsql"), ("table", "__EFMigrationsHistory"), ("table", "users")],
            efTables);

        var foreignEx = Assert.Throws<InvalidOperationException>(() =>
            TenderAgreementAdminEndToEndAcceptanceTests.EnsureSafeCatalogForReset(
                [("table", "foreign_app_data")],
                efTables));
        Assert.Contains("foreign_app_data", foreignEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void E2e_and_r2_guards_require_separate_approved_databases_and_visibly_skip_when_unset()
    {
        var e2eAttr = new LocalPostgresE2eFactAttribute();
        Assert.Contains("NOT_RUN", e2eAttr.Skip, StringComparison.Ordinal);

        var r2Attr = new LocalLiveR2E2eFactAttribute();
        Assert.Contains("NOT_RUN", r2Attr.Skip, StringComparison.Ordinal);

        // Missing approval fails closed
        Assert.Throws<InvalidOperationException>(() =>
            EndToEndPostgresApiTests.RequireApprovedE2eConnection(liveR2Mode: false, name => name switch
            {
                EndToEndPostgresApiTests.ConnectionVariable => $"Host=127.0.0.1;Port=5432;Database={EndToEndPostgresApiTests.LocalE2eDatabaseName};Username=u",
                _ => null
            }));

        // Cross-mode confusion rejected (R2 DB cannot run LocalE2e and vice versa)
        Assert.Throws<InvalidOperationException>(() =>
            EndToEndPostgresApiTests.RequireApprovedE2eConnection(liveR2Mode: false, name => name switch
            {
                EndToEndPostgresApiTests.ConnectionVariable => $"Host=127.0.0.1;Port=5432;Database={EndToEndPostgresApiTests.LiveR2DatabaseName};Username=u",
                EndToEndPostgresApiTests.ApprovalVariable => EndToEndPostgresApiTests.LiveR2DatabaseName,
                _ => null
            }));

        Assert.Throws<InvalidOperationException>(() =>
            EndToEndPostgresApiTests.RequireApprovedE2eConnection(liveR2Mode: true, name => name switch
            {
                EndToEndPostgresApiTests.ConnectionVariable => $"Host=127.0.0.1;Port=5432;Database={EndToEndPostgresApiTests.LocalE2eDatabaseName};Username=u",
                EndToEndPostgresApiTests.ApprovalVariable => EndToEndPostgresApiTests.LocalE2eDatabaseName,
                _ => null
            }));

        var validLocal = EndToEndPostgresApiTests.RequireApprovedE2eConnection(liveR2Mode: false, name => name switch
        {
            EndToEndPostgresApiTests.ConnectionVariable => $"Host=127.0.0.1;Port=5432;Database={EndToEndPostgresApiTests.LocalE2eDatabaseName};Username=u;Password={SentinelSecret}",
            EndToEndPostgresApiTests.ApprovalVariable => EndToEndPostgresApiTests.LocalE2eDatabaseName,
            _ => null
        });
        Assert.Contains(EndToEndPostgresApiTests.LocalE2eDatabaseName, validLocal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(M3ActivationReadinessTests), nameof(M3ActivationReadinessTests.Live_activation_case_is_not_authorized))]
    [InlineData(typeof(M5LiveDatabaseReadinessTests), nameof(M5LiveDatabaseReadinessTests.Live_database_case_is_not_authorized))]
    [InlineData(typeof(M6LiveDatabaseReadinessTests), nameof(M6LiveDatabaseReadinessTests.Live_financial_database_case_is_not_authorized))]
    [InlineData(typeof(M7LiveAdminReadinessTests), nameof(M7LiveAdminReadinessTests.Live_admin_journey_is_not_authorized))]
    public void Readiness_placeholder_theories_are_visibly_skipped_and_never_pass_silently(Type testClass, string methodName)
    {
        var method = testClass.GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(method);
        var theory = method!.GetCustomAttribute<TheoryAttribute>();
        Assert.NotNull(theory);
        Assert.Contains("NOT_RUN", theory!.Skip, StringComparison.Ordinal);
    }
}
