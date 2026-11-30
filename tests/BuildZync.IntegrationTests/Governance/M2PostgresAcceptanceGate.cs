using Npgsql;

namespace BuildZync.IntegrationTests;

/// <summary>
/// M2 PostgreSQL gate. No disposable database name is authorized.
/// Rejecting a target never opens a connection and never creates or migrates a database.
/// </summary>
public static class M2PostgresAcceptanceGate
{
    public const string ConnectionVariable = "BUILDZYNC_M2_13_POSTGRES_CONNECTION";

    public const string ApprovalVariable = "BUILDZYNC_M2_13_POSTGRES_APPROVAL";

    public const string LatestMigrationId = "20261130083011_AddM5MediaUploadIntentsM6FinanceAndUniqueConstraints";

    public const string ProposedM811DatabaseName = "buildzync_m811_m2_tender_20261129";

    public const int MinimumServerVersionNum = 160000;

    /// <summary>
    /// Authorized disposable local database provisioned for M2 / M8-11 PostgreSQL acceptance.
    /// </summary>
    public static readonly string? AuthorizedDatabaseName = ProposedM811DatabaseName;

    public static readonly string[] ProtectedDatabases =
    [
        "postgres",
        "template0",
        "template1",
        "buildzync_dev",
        "buildzync_dev3_local",
        "buildzync_migration_test",
        "buildzync_m0_fresh_test",
        "buildzync_m0_pg18_vector_sandbox",
        "buildzync_m1_d02_verify_20261122",
        "buildzync_model_check",
        "buildzync_m004_migration_acceptance_20261125_4d9c6a",
        "buildzync_m004_fresh_20261128",
        "buildzync_m004_upgrade_20261128",
        "buildzync_m805_restore_20261129",
        "buildzync_m102_session_acceptance_20261125_61022a9",
        "buildzync_m1_auth_test",
        "buildzync_m002_pgvector_sandbox"
    ];

    public static NpgsqlConnectionStringBuilder Require(string? raw, string? approval)
    {
        PostgresTestTargetGuard.EnsureNoRedirectingEnvironment("M2");

        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException("M2 PostgreSQL acceptance has no authorized connection.");
        }

        NpgsqlConnectionStringBuilder target;
        try
        {
            target = new NpgsqlConnectionStringBuilder(raw);
        }
        catch (Exception)
        {
            throw new InvalidOperationException("M2 PostgreSQL connection configuration is malformed.");
        }

        if (ProtectedDatabases.Contains(target.Database, StringComparer.OrdinalIgnoreCase)
            || PostgresTestTargetGuard.ProtectedDatabases.Contains(target.Database ?? string.Empty))
        {
            throw new InvalidOperationException("M2 refuses the protected database.");
        }

        var host = target.Host ?? "";
        if (!string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            || host.Contains(',', StringComparison.Ordinal)
            || CountAssignments(raw, "Host") + CountAssignments(raw, "Server") > 1
            || target.Port != 5432
            || string.IsNullOrWhiteSpace(target.Database)
            || string.IsNullOrWhiteSpace(target.Username)
            || !string.IsNullOrWhiteSpace(target.SearchPath)
            || !string.IsNullOrWhiteSpace(target.Options)
            || !string.IsNullOrWhiteSpace(target.TargetSessionAttributes)
            || target.LoadBalanceHosts)
        {
            throw new InvalidOperationException("M2 target is not an exact approved loopback database.");
        }

        try
        {
            PostgresTestTargetGuard.RequireApprovedTarget(
                new PostgresTargetRule("M2", [target.Database], RequireApprovalMatch: false, LiteralLoopbackOnly: true),
                raw,
                approvalValue: null);
        }
        catch
        {
            throw new InvalidOperationException("M2 target is not an exact approved loopback database.");
        }

        if (!string.Equals(approval, target.Database, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("M2 approval does not match the database name.");
        }

        if (string.IsNullOrWhiteSpace(AuthorizedDatabaseName)
            || !string.Equals(target.Database, AuthorizedDatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("M2 has no authorized disposable database.");
        }

        return target;
    }

    /// <summary>
    /// Classifies a future provider failure without copying its message.
    /// The returned exception has no inner exception, so a report cannot echo a password or connection string.
    /// </summary>
    public static InvalidOperationException Report(Exception exception)
    {
        return new InvalidOperationException(Describe(exception));
    }

    public static string Describe(Exception exception)
    {
        var evidence = new System.Text.StringBuilder();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            evidence.Append(' ').Append(current.GetType().Name).Append(' ').Append(current.Message);
        }

        var text = evidence.ToString();
        if (Has(text, "28P01") || Has(text, "password authentication failed"))
        {
            return "M2 PostgreSQL acceptance failed: authentication was rejected.";
        }

        if (Has(text, "3D000"))
        {
            return "M2 PostgreSQL acceptance failed: the database was not found.";
        }

        if (Has(text, "42P01"))
        {
            return "M2 PostgreSQL acceptance failed: a required relation was missing.";
        }

        if (Has(text, "timeout") || Has(text, "timed out"))
        {
            return "M2 PostgreSQL acceptance failed: the connection timed out.";
        }

        if (Has(text, "actively refused") || Has(text, "connection refused") || Has(text, "failed to connect"))
        {
            return "M2 PostgreSQL acceptance failed: the connection was refused.";
        }

        return "M2 PostgreSQL acceptance failed: " + exception.GetType().Name + ".";
    }

    private static bool Has(string text, string value) =>
        text.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static int CountAssignments(string raw, string key)
    {
        var count = 0;
        var remainder = raw;
        var needle = key + "=";
        while (true)
        {
            var index = remainder.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return count;
            }

            if (index == 0 || remainder[index - 1] == ';')
            {
                count++;
            }

            remainder = remainder[(index + needle.Length)..];
        }
    }
}

public sealed class M2PostgresFactAttribute : FactAttribute
{
    public M2PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(M2PostgresAcceptanceGate.AuthorizedDatabaseName))
        {
            Skip = "NOT_RUN. No disposable M2 PostgreSQL database is authorized. This test must not connect.";
            return;
        }

        var connection = Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ConnectionVariable);
        var approval = Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ApprovalVariable);
        if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(approval))
        {
            Skip = "NOT_RUN. The authorized M2 connection and matching approval variable are not both set.";
        }
    }
}
