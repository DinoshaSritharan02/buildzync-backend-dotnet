namespace BuildZync.IntegrationTests;

/// <summary>
/// Database-free proof that the M2 gate rejects every current target.
/// These tests never open a connection.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M213PostgresAcceptanceGuardTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("invalid;connection;string", "buildzync_dev")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_dev;Username=test", "buildzync_dev")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m0_fresh_test;Username=test", "buildzync_m0_fresh_test")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_model_check;Username=test;Password=sentinel-value", "buildzync_model_check")]
    [InlineData("Host=remote.example;Port=5432;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    [InlineData("Host=127.0.0.1;Port=5433;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=test", "other")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_migration_acceptance_20261125_4d9c6a;Username=test", "buildzync_m004_migration_acceptance_20261125_4d9c6a")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_fresh_20261128;Username=test", "buildzync_m004_fresh_20261128")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m004_upgrade_20261128;Username=test", "buildzync_m004_upgrade_20261128")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m805_restore_20261129;Username=test", "buildzync_m805_restore_20261129")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m102_session_acceptance_20261125_61022a9;Username=test", "buildzync_m102_session_acceptance_20261125_61022a9")]
    [InlineData("Host=localhost;Port=5432;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    [InlineData("Host=::1;Port=5432;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    [InlineData("Host=0.0.0.0;Port=5432;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    [InlineData("Host=127.0.0.2;Port=5432;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    [InlineData("Host=127.1;Port=5432;Database=buildzync_m2_unissued;Username=test", "buildzync_m2_unissued")]
    public void Guard_rejects_every_current_target(string? raw, string? approval)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => M2PostgresAcceptanceGate.Require(raw, approval));
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sentinel-value", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Guard_keeps_unconfigured_or_unapproved_disposable_targets_skipped_and_blocked()
    {
        Assert.Equal(M2PostgresAcceptanceGate.ProposedM811DatabaseName, M2PostgresAcceptanceGate.AuthorizedDatabaseName);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ConnectionVariable))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ApprovalVariable)))
        {
            var attribute = new M2PostgresFactAttribute();
            Assert.Contains("NOT_RUN", attribute.Skip, StringComparison.Ordinal);
        }

        var mismatch = Assert.Throws<InvalidOperationException>(() => M2PostgresAcceptanceGate.Require(
            $"Host=127.0.0.1;Port=5432;Database={M2PostgresAcceptanceGate.ProposedM811DatabaseName};Username=test",
            null));
        Assert.Contains("does not match", mismatch.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=test;Search Path=public")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=test;Options=-c statement_timeout=1")]
    [InlineData("Host=127.0.0.1,192.0.2.1;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    [InlineData("Host=localhost;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    [InlineData("Host=::1;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    [InlineData("Host=0.0.0.0;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    [InlineData("Host=127.0.0.2;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    [InlineData("Host=127.1;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    [InlineData("Host=10.0.0.1;Host=127.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    [InlineData("Server=127.0.0.1;Host=10.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=test")]
    public void Guard_rejects_ambiguous_targets_before_the_authorization_check(string raw)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            M2PostgresAcceptanceGate.Require(raw, "buildzync_m2_unissued"));
        Assert.True(
            ex.Message.Contains("not an exact approved loopback", StringComparison.Ordinal)
            || ex.Message.Contains("malformed", StringComparison.Ordinal),
            ex.Message);
        Assert.DoesNotContain("no authorized disposable database", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Guard_accepts_only_literal_loopback_and_exact_authorized_disposable_target()
    {
        var unapprovedEx = Assert.Throws<InvalidOperationException>(() => M2PostgresAcceptanceGate.Require(
            "Host=127.0.0.1;Port=5432;Database=buildzync_m2_unissued;Username=test",
            "buildzync_m2_unissued"));
        Assert.Contains("no authorized disposable database", unapprovedEx.Message, StringComparison.Ordinal);

        var approved = M2PostgresAcceptanceGate.Require(
            $"Host=127.0.0.1;Port=5432;Database={M2PostgresAcceptanceGate.ProposedM811DatabaseName};Username=test",
            M2PostgresAcceptanceGate.ProposedM811DatabaseName);
        Assert.Equal(M2PostgresAcceptanceGate.ProposedM811DatabaseName, approved.Database);
    }

    [Fact]
    public void Guard_rejects_localhost_as_a_non_literal_host()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => M2PostgresAcceptanceGate.Require(
            "Host=localhost;Port=5432;Database=buildzync_m2_unissued;Username=test;Password=sentinel-value",
            "buildzync_m2_unissued"));
        Assert.Contains("not an exact approved loopback", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel-value", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("28P01 password authentication failed for user postgres Password=hunter2 Host=secret.example", "authentication was rejected")]
    [InlineData("3D000 database \"buildzync_dev\" does not exist Password=hunter2", "database was not found")]
    [InlineData("42P01 relation \"__EFMigrationsHistory\" does not exist Password=hunter2", "required relation was missing")]
    [InlineData("The connection attempt timed out Host=127.0.0.1;Password=hunter2", "connection timed out")]
    [InlineData("No connection could be made because the target machine actively refused it Password=hunter2", "connection was refused")]
    public void Failure_report_keeps_the_category_and_drops_the_connection_string(string providerText, string category)
    {
        var reported = M2PostgresAcceptanceGate.Report(new InvalidOperationException(providerText));
        Assert.Contains(category, reported.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", reported.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", reported.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret.example", reported.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("buildzync_dev", reported.ToString(), StringComparison.Ordinal);
        Assert.Null(reported.InnerException);
    }

    [Fact]
    public void Failure_report_uses_the_exception_type_when_the_provider_text_has_no_known_category()
    {
        var secret = new Exception("Host=127.0.0.1;Username=postgres;Password=sentinel-value;Database=buildzync_dev");
        var reported = M2PostgresAcceptanceGate.Report(new IOException("provider failure", secret));
        Assert.Contains("IOException", reported.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel-value", reported.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", reported.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("postgres", reported.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("buildzync_dev", reported.ToString(), StringComparison.Ordinal);
        Assert.Null(reported.InnerException);
    }

    [Fact(Skip = "M2 live PostgreSQL acceptance is NOT_RUN. No disposable database is authorized.")]
    public void Live_acceptance_is_not_authorized()
    {
        M2PostgresAcceptanceGate.Require(
            Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ConnectionVariable),
            Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ApprovalVariable));
    }
}
