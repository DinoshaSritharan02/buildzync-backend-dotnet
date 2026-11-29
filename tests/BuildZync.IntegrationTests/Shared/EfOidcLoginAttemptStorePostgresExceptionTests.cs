using BuildZync.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public sealed class EfOidcLoginAttemptStorePostgresExceptionTests
{
    // =========================================================================
    // Part 1: Classifier Tests (IsExpectedConsumptionConstraintViolation)
    // =========================================================================

    [Theory]
    [InlineData("ix_oidc_login_attempts_proof_fingerprint")]
    [InlineData("ix_oidc_login_attempts_onboarding_ticket_hash")]
    public void Classifier_accepts_exact_ordinal_23505_matches(string constraintName)
    {
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            PostgresErrorCodes.UniqueViolation,
            constraintName);

        Assert.True(isExpected);
    }

    [Theory]
    [InlineData(null, "ix_oidc_login_attempts_proof_fingerprint")]
    [InlineData("23505", null)]
    [InlineData(null, null)]
    [InlineData("23505", "")]
    [InlineData("23505", "   ")]
    public void Classifier_rejects_null_empty_or_whitespace_names(string? sqlState, string? constraintName)
    {
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            sqlState,
            constraintName);

        Assert.False(isExpected);
    }

    [Theory]
    [InlineData("IX_OIDC_LOGIN_ATTEMPTS_PROOF_FINGERPRINT")]
    [InlineData("Ix_Oidc_Login_Attempts_Proof_Fingerprint")]
    [InlineData("IX_OIDC_LOGIN_ATTEMPTS_ONBOARDING_TICKET_HASH")]
    public void Classifier_rejects_wrong_case_ordinal_mismatches(string constraintName)
    {
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            PostgresErrorCodes.UniqueViolation,
            constraintName);

        Assert.False(isExpected);
    }

    [Theory]
    [InlineData("prefix_ix_oidc_login_attempts_proof_fingerprint")]
    [InlineData("ix_oidc_login_attempts_proof_fingerprint_extra")]
    [InlineData("ix_oidc_login_attempts_proof_fingerprint_2")]
    [InlineData("proof_fingerprint")]
    [InlineData("ix_oidc_login_attempts_onboarding_ticket")]
    public void Classifier_rejects_prefix_suffix_and_lookalikes(string constraintName)
    {
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            PostgresErrorCodes.UniqueViolation,
            constraintName);

        Assert.False(isExpected);
    }

    [Theory]
    [InlineData("ix_users_email")]
    [InlineData("ix_organisations_slug")]
    [InlineData("pk_oidc_login_attempts")]
    public void Classifier_rejects_unrelated_unique_indexes(string constraintName)
    {
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            PostgresErrorCodes.UniqueViolation,
            constraintName);

        Assert.False(isExpected);
    }

    [Theory]
    [InlineData("ck_oidc_login_attempts_consumed_state")]
    [InlineData("ck_oidc_login_attempts_ticket_state")]
    [InlineData("ck_oidc_login_attempts_platform")]
    [InlineData("ck_oidc_login_attempts_category")]
    public void Classifier_rejects_check_constraint_invariant_failures(string constraintName)
    {
        // Check constraints (23514) indicate invalid application state/invariant violation,
        // which must propagate to host visibility rather than being treated as safe rejection.
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            PostgresErrorCodes.CheckViolation,
            constraintName);

        Assert.False(isExpected);
    }

    [Theory]
    [InlineData("23514", "ix_oidc_login_attempts_proof_fingerprint")]
    [InlineData("23503", "ix_oidc_login_attempts_proof_fingerprint")]
    [InlineData("42P01", "ix_oidc_login_attempts_proof_fingerprint")]
    [InlineData("40001", "ix_oidc_login_attempts_proof_fingerprint")]
    public void Classifier_rejects_mismatched_sqlstate_with_correct_name(string sqlState, string constraintName)
    {
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            sqlState,
            constraintName);

        Assert.False(isExpected);
    }

    [Theory]
    [InlineData("08000", "connection_exception")]
    [InlineData("08006", "connection_failure")]
    [InlineData("57P01", "admin_shutdown")]
    [InlineData("57014", "query_canceled_timeout")]
    [InlineData("40P01", "deadlock_detected")]
    [InlineData("42601", "syntax_error")]
    [InlineData("53300", "too_many_connections")]
    [InlineData("XX000", "internal_error")]
    public void Classifier_rejects_operational_faults_and_outages(string sqlState, string constraintName)
    {
        var isExpected = EfOidcLoginAttemptStore.IsExpectedConsumptionConstraintViolation(
            sqlState,
            constraintName);

        Assert.False(isExpected);
    }

    // =========================================================================
    // Part 2: Command-Path Regression Tests (Exercising Store Method Directly)
    // =========================================================================

    [Fact]
    public void CommandPath_converts_direct_proof_fingerprint_unique_violation_into_safe_rejection()
    {
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => throw CreatePostgresException(
                PostgresErrorCodes.UniqueViolation,
                EfOidcLoginAttemptStore.ProofFingerprintIndexName));

        var result = Consume(store, "att_test", "fp_duplicate");

        Assert.False(result);
    }

    [Fact]
    public void CommandPath_converts_direct_onboarding_ticket_hash_unique_violation_into_safe_rejection()
    {
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => throw CreatePostgresException(
                PostgresErrorCodes.UniqueViolation,
                EfOidcLoginAttemptStore.OnboardingTicketHashIndexName));

        var result = Consume(store, "att_test", "fp_unique");

        Assert.False(result);
    }

    [Fact]
    public void CommandPath_converts_wrapped_dbupdateexception_with_expected_postgres_inner_into_safe_rejection()
    {
        var pgEx = CreatePostgresException(
            PostgresErrorCodes.UniqueViolation,
            EfOidcLoginAttemptStore.ProofFingerprintIndexName);
        var dbEx = new DbUpdateException("Wrapped update exception", pgEx);

        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => throw dbEx);

        var result = Consume(store, "att_test", "fp_duplicate");

        Assert.False(result);
    }

    [Theory]
    [InlineData("08006", "connection_failure")]
    [InlineData("57014", "query_canceled_timeout")]
    [InlineData("40P01", "deadlock_detected")]
    public void CommandPath_propagates_operational_and_outage_exceptions(string sqlState, string? constraintName)
    {
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => throw CreatePostgresException(sqlState, constraintName));

        var ex = Assert.Throws<PostgresException>(() =>
            Consume(store, "att_test", "fp_test"));

        Assert.Equal(sqlState, ex.SqlState);
    }

    [Fact]
    public void CommandPath_propagates_check_constraint_invariant_failure()
    {
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => throw CreatePostgresException(
                PostgresErrorCodes.CheckViolation,
                "ck_oidc_login_attempts_consumed_state"));

        var ex = Assert.Throws<PostgresException>(() =>
            Consume(store, "att_test", "fp_test"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
        Assert.Equal("ck_oidc_login_attempts_consumed_state", ex.ConstraintName);
    }

    [Fact]
    public void CommandPath_propagates_unrelated_unique_violation()
    {
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => throw CreatePostgresException(
                PostgresErrorCodes.UniqueViolation,
                "ix_users_email"));

        var ex = Assert.Throws<PostgresException>(() =>
            Consume(store, "att_test", "fp_test"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, ex.SqlState);
        Assert.Equal("ix_users_email", ex.ConstraintName);
    }

    [Fact]
    public void CommandPath_returns_true_when_one_row_is_affected()
    {
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => 1);

        var result = Consume(store, "att_test", "fp_test");

        Assert.True(result);
    }

    [Fact]
    public void CommandPath_returns_false_when_zero_rows_affected_without_throwing()
    {
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (sql, p) => 0);

        var result = Consume(store, "att_test", "fp_test");

        Assert.False(result);
    }

    [Fact]
    public void CommandPath_rejects_missing_or_untrusted_identity_before_database_execution()
    {
        var executed = false;
        var store = new EfOidcLoginAttemptStore(
            null!,
            logger: null,
            rawSqlExecutor: (_, _) =>
            {
                executed = true;
                return 1;
            });

        Assert.False(store.TryConsumeAtomic("att_test", "fp_test", DateTimeOffset.UtcNow));
        Assert.False(store.TryConsumeAtomic(
            "att_test",
            "fp_test",
            DateTimeOffset.UtcNow,
            "https://attacker.invalid",
            "subject"));
        Assert.False(executed);
    }

    private static bool Consume(EfOidcLoginAttemptStore store, string attemptId, string fingerprint) =>
        store.TryConsumeAtomic(
            attemptId,
            fingerprint,
            DateTimeOffset.UtcNow,
            BuildZync.Application.Identity.GoogleOidc.GoogleOidcIssuers.Accounts,
            "test-google-subject");

    private static PostgresException CreatePostgresException(string sqlState, string? constraintName)
    {
        return new PostgresException(
            "Simulated database error",
            "ERROR",
            "ERROR",
            sqlState,
            constraintName: constraintName);
    }
}
