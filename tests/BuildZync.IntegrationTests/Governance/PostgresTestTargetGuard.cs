using System.Net;
using Npgsql;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Target policy descriptor validated by <see cref="PostgresTestTargetGuard"/> before
/// opening any live PostgreSQL connection or executing migrations / resets / storage calls.
/// </summary>
public sealed record PostgresTargetRule(
    string ContextName,
    IReadOnlyCollection<string> ApprovedDatabases,
    bool RequireApprovalMatch = true,
    bool LiteralLoopbackOnly = false,
    string? ExpectedUsername = null,
    bool RejectDatabaseAliases = true);

/// <summary>
/// Shared fail-closed PostgreSQL connection target guard for opt-in acceptance and E2E tests.
/// Rejects protected databases, non-loopback or non-5432 targets, URI redirection, duplicate or
/// conflicting connection parameters, PostgreSQL environment overrides, and credential disclosure.
/// </summary>
public static class PostgresTestTargetGuard
{
    public const int ApprovedPort = 5432;

    public static readonly IReadOnlyList<string> RedirectingEnvironmentVariables =
    [
        "PGHOST", "PGHOSTADDR", "PGPORT", "PGDATABASE", "PGUSER",
        "PGSERVICE", "PGSERVICEFILE", "PGOPTIONS", "PGPASSFILE"
    ];

    public static readonly IReadOnlySet<string> ProtectedDatabases =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "postgres",
            "template0",
            "template1",
            "buildzync_dev",
            "buildzync_dev3_local",
            "buildzync_migration_test",
            "buildzync_m0_fresh_test",
            "buildzync_m0_pg18_vector_sandbox",
            "buildzync_m1_d02_verify_20261122",
            "buildzync_m002_pgvector_sandbox",
            "buildzync_model_check",
            "buildzync_m004_migration_acceptance_20261125_4d9c6a",
            "buildzync_m004_fresh_20261128",
            "buildzync_m004_upgrade_20261128",
            "buildzync_m805_restore_20261129"
        };

    public static void EnsureNoRedirectingEnvironment(
        string contextName,
        Func<string, string?>? readEnv = null)
    {
        var getVar = readEnv ?? Environment.GetEnvironmentVariable;
        foreach (var variable in RedirectingEnvironmentVariables)
        {
            if (!string.IsNullOrWhiteSpace(getVar(variable)))
            {
                throw new InvalidOperationException(
                    $"{contextName} requires clearing PostgreSQL environment variable '{variable}' to prevent redirection.");
            }
        }
    }

    public static NpgsqlConnectionStringBuilder RequireApprovedTarget(
        PostgresTargetRule rule,
        string? rawConnection,
        string? approvalValue,
        Func<string, string?>? readEnv = null)
    {
        ArgumentNullException.ThrowIfNull(rule);

        EnsureNoRedirectingEnvironment(rule.ContextName, readEnv);

        if (string.IsNullOrWhiteSpace(rawConnection))
        {
            throw new InvalidOperationException($"{rule.ContextName} PostgreSQL connection is not configured.");
        }

        var trimmedStart = rawConnection.TrimStart();
        if (trimmedStart.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            || trimmedStart.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            || trimmedStart.Contains("://", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{rule.ContextName} must not use a URI or redirection connection string.");
        }

        ValidateConnectionTokens(rule, rawConnection);

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(rawConnection);
        }
        catch
        {
            throw new InvalidOperationException($"{rule.ContextName} PostgreSQL connection string is malformed.");
        }

        if (string.IsNullOrWhiteSpace(builder.Database))
        {
            throw new InvalidOperationException($"{rule.ContextName} connection string must specify an explicit Database.");
        }

        if (ProtectedDatabases.Contains(builder.Database.Trim()))
        {
            throw new InvalidOperationException(
                $"{rule.ContextName} refuses protected database '{builder.Database.Trim()}'.");
        }

        if (rule.ApprovedDatabases.Count == 0
            || !rule.ApprovedDatabases.Contains(builder.Database, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"{rule.ContextName} target database '{builder.Database}' is not explicitly approved.");
        }

        if (rule.RequireApprovalMatch && !string.Equals(approvalValue, builder.Database, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{rule.ContextName} approval variable does not match the connection database.");
        }

        if (!IsApprovedLocalEndpoint(builder.Host, rule.LiteralLoopbackOnly)
            || builder.Port != ApprovedPort
            || string.IsNullOrWhiteSpace(builder.Username)
            || !string.IsNullOrWhiteSpace(builder.SearchPath)
            || !string.IsNullOrWhiteSpace(builder.Options)
            || !string.IsNullOrWhiteSpace(builder.TargetSessionAttributes)
            || builder.LoadBalanceHosts)
        {
            throw new InvalidOperationException(
                $"{rule.ContextName} target must be an approved local loopback endpoint on port {ApprovedPort} without redirection.");
        }

        if (rule.ExpectedUsername is not null
            && !string.Equals(builder.Username, rule.ExpectedUsername, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{rule.ContextName} requires the dedicated database role '{rule.ExpectedUsername}'.");
        }

        return builder;
    }

    public static bool IsAuthorizedTargetConfigured(
        PostgresTargetRule rule,
        string connectionVariable,
        string? approvalVariable,
        Func<string, string?>? readEnv = null)
    {
        var getVar = readEnv ?? Environment.GetEnvironmentVariable;
        var raw = getVar(connectionVariable);
        var approval = approvalVariable is null ? null : getVar(approvalVariable);
        if (string.IsNullOrWhiteSpace(raw) || (rule.RequireApprovalMatch && string.IsNullOrWhiteSpace(approval)))
        {
            return false;
        }

        try
        {
            RequireApprovedTarget(rule, raw, approval, getVar);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsApprovedLocalEndpoint(string? host, bool literalLoopbackOnly)
    {
        if (string.IsNullOrWhiteSpace(host) || host.IndexOfAny([',', '/', '\\', ':', ' ']) >= 0)
        {
            return false;
        }

        if (literalLoopbackOnly)
        {
            return string.Equals(host, "127.0.0.1", StringComparison.Ordinal);
        }

        if (host is not ("127.0.0.1" or "localhost"))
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

    public static InvalidOperationException RedactException(Exception exception, string contextLabel)
    {
        var typeName = exception.GetType().Name;
        return new InvalidOperationException($"{contextLabel} failed safely ({typeName}). Connection details withheld.");
    }

    private static void ValidateConnectionTokens(PostgresTargetRule rule, string raw)
    {
        var seenRawKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenSlots = new HashSet<string>(StringComparer.Ordinal);

        var i = 0;
        var len = raw.Length;
        while (i < len)
        {
            while (i < len && (char.IsWhiteSpace(raw[i]) || raw[i] == ';'))
            {
                i++;
            }

            if (i >= len)
            {
                break;
            }

            var keyStart = i;
            while (i < len && raw[i] != '=' && raw[i] != ';')
            {
                i++;
            }

            if (i >= len || raw[i] != '=')
            {
                throw new InvalidOperationException($"{rule.ContextName} PostgreSQL connection string is malformed.");
            }

            var key = raw[keyStart..i].Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new InvalidOperationException($"{rule.ContextName} PostgreSQL connection string is malformed.");
            }

            i++; // skip '='
            while (i < len && char.IsWhiteSpace(raw[i]))
            {
                i++;
            }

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
                {
                    throw new InvalidOperationException($"{rule.ContextName} PostgreSQL connection string is malformed.");
                }

                while (i < len && char.IsWhiteSpace(raw[i]))
                {
                    i++;
                }

                if (i < len && raw[i] != ';')
                {
                    throw new InvalidOperationException($"{rule.ContextName} PostgreSQL connection string is malformed.");
                }

                if (i < len && raw[i] == ';')
                {
                    i++;
                }
            }
            else
            {
                while (i < len && raw[i] != ';')
                {
                    i++;
                }

                if (i < len && raw[i] == ';')
                {
                    i++;
                }
            }

            var compactKey = new string(key.Where(c => !char.IsWhiteSpace(c) && c != '_').ToArray()).ToLowerInvariant();
            if (!seenRawKeys.Add(compactKey))
            {
                throw new InvalidOperationException($"{rule.ContextName} connection string contains duplicate parameter keys.");
            }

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
            {
                throw new InvalidOperationException($"{rule.ContextName} connection string contains conflicting target parameters.");
            }

            if (rule.RejectDatabaseAliases && compactKey is "initialcatalog" or "db")
            {
                throw new InvalidOperationException($"{rule.ContextName} connection string uses an unapproved database alias.");
            }

            if (slot is "searchpath" or "options" or "targetsessionattributes" or "loadbalancehosts"
                or "hostrecheckseconds" or "service" or "passfile" or "hostaddr")
            {
                throw new InvalidOperationException($"{rule.ContextName} connection string contains forbidden redirection parameters.");
            }
        }
    }
}
