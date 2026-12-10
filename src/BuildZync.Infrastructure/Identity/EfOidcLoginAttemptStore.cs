using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BuildZync.Infrastructure.Identity;

public sealed class EfOidcLoginAttemptStore : IOidcLoginAttemptStore
{
    public const string ProofFingerprintIndexName = "ix_oidc_login_attempts_proof_fingerprint";
    public const string OnboardingTicketHashIndexName = "ix_oidc_login_attempts_onboarding_ticket_hash";

    private readonly BuildZyncDbContext _dbContext;
    private readonly ILogger<EfOidcLoginAttemptStore>? _logger;
    private readonly Func<string, object?[], int>? _rawSqlExecutor;

    public EfOidcLoginAttemptStore(
        BuildZyncDbContext dbContext,
        ILogger<EfOidcLoginAttemptStore>? logger = null)
        : this(dbContext, logger, null)
    {
    }

    internal EfOidcLoginAttemptStore(
        BuildZyncDbContext dbContext,
        ILogger<EfOidcLoginAttemptStore>? logger,
        Func<string, object?[], int>? rawSqlExecutor)
    {
        _dbContext = dbContext;
        _logger = logger;
        _rawSqlExecutor = rawSqlExecutor;
    }

    public OidcLoginAttempt? Find(string attemptId)
    {
        var entity = _dbContext.OidcLoginAttempts
            .AsNoTracking()
            .FirstOrDefault(a => a.Id == attemptId);

        if (entity is null)
        {
            return null;
        }

        return new OidcLoginAttempt
        {
            AttemptId = entity.Id,
            State = entity.StateHash,
            Nonce = entity.NonceHash,
            ClientPlatform = entity.ClientPlatform,
            RequestedCategory = entity.RequestedCategory,
            ExpectedAudience = entity.Audience,
            ExpiresAt = entity.ExpiresAt,
            Consumed = entity.ConsumedAt != null
        };
    }

    public void Add(OidcLoginAttempt attempt)
    {
        var entity = new OidcLoginAttemptEntity
        {
            Id = attempt.AttemptId,
            StateHash = Hash(attempt.State),
            NonceHash = Hash(attempt.Nonce),
            Audience = attempt.ExpectedAudience,
            ClientPlatform = attempt.ClientPlatform,
            RequestedCategory = attempt.RequestedCategory,
            ExpiresAt = attempt.ExpiresAt,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _dbContext.OidcLoginAttempts.Add(entity);
        _dbContext.SaveChanges();
    }

    public bool TryConsume(string attemptId)
    {
        // Legacy callers do not carry a verified provider identity. Refuse to
        // consume rather than write invented issuer/subject values.
        return false;
    }

    public bool TryRememberProof(string proofFingerprint)
    {
        return true;
    }

    public bool TryConsumeAtomic(
        string attemptId,
        string proofFingerprint,
        DateTimeOffset now,
        string? verifiedIssuer = null,
        string? verifiedSubject = null,
        string? verifiedEmail = null,
        bool emailVerifiedAtProof = false,
        string? onboardingTicketHash = null,
        DateTimeOffset? ticketExpiresAt = null)
    {
        if (!GoogleOidcIssuers.IsTrusted(verifiedIssuer)
            || string.IsNullOrWhiteSpace(verifiedSubject)
            || verifiedSubject.Length > 255
            || (verifiedEmail is not null && verifiedEmail.Length > 255))
        {
            return false;
        }

        const string sql =
            """
            UPDATE oidc_login_attempts
            SET consumed_at = {0},
                proof_fingerprint = {1},
                verified_issuer = {2},
                verified_subject = {3},
                verified_email = {4},
                email_verified_at_proof = {5},
                onboarding_ticket_hash = {6},
                ticket_expires_at = {7}
            WHERE id = {8}
              AND consumed_at IS NULL
              AND expires_at > {0}
            """;

        object?[] parameters =
        [
            now,
            proofFingerprint,
            verifiedIssuer,
            verifiedSubject,
            verifiedEmail,
            emailVerifiedAtProof,
            onboardingTicketHash,
            ticketExpiresAt,
            attemptId
        ];

        try
        {
            var rowsAffected = _rawSqlExecutor != null
                ? _rawSqlExecutor(sql, parameters)
                : _dbContext.Database.ExecuteSqlRaw(sql, parameters!);

            return rowsAffected == 1;
        }
        catch (PostgresException ex) when (IsExpectedConsumptionConstraintViolation(ex.SqlState, ex.ConstraintName))
        {
            _logger?.LogWarning(
                "OIDC attempt atomic consumption rejected by database constraint: SQLSTATE={SqlState}, Constraint={ConstraintName}",
                ex.SqlState,
                ex.ConstraintName);
            return false;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pgEx && IsExpectedConsumptionConstraintViolation(pgEx.SqlState, pgEx.ConstraintName))
        {
            _logger?.LogWarning(
                "OIDC attempt atomic consumption rejected by database constraint: SQLSTATE={SqlState}, Constraint={ConstraintName}",
                pgEx.SqlState,
                pgEx.ConstraintName);
            return false;
        }
    }

    public bool TryRedeemOnboardingTicket(
        string onboardingTicketHash,
        DateTimeOffset now,
        out OidcLoginAttemptEntity? attempt)
    {
        attempt = null;
        var attempts = _dbContext.OidcLoginAttempts
            .FromSqlInterpolated(
                $"""
                UPDATE oidc_login_attempts
                SET ticket_redeemed_at = {now}
                WHERE onboarding_ticket_hash = {onboardingTicketHash}
                  AND ticket_redeemed_at IS NULL
                  AND ticket_expires_at > {now}
                RETURNING *
                """)
            .ToList();

        if (attempts.Count == 1)
        {
            attempt = attempts[0];
            return true;
        }

        return false;
    }

    public static bool IsExpectedConsumptionConstraintViolation(string? sqlState, string? constraintName)
    {
        if (sqlState is null || constraintName is null)
        {
            return false;
        }

        if (!string.Equals(sqlState, PostgresErrorCodes.UniqueViolation, StringComparison.Ordinal))
        {
            return false;
        }

        return string.Equals(constraintName, ProofFingerprintIndexName, StringComparison.Ordinal)
            || string.Equals(constraintName, OnboardingTicketHashIndexName, StringComparison.Ordinal);
    }

    private static string Hash(string value)
    {
        if (value.Length == 64 && IsHex(value))
        {
            return value;
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }

    private static bool IsHex(string value)
    {
        foreach (var c in value)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
            {
                return false;
            }
        }
        return true;
    }
}
