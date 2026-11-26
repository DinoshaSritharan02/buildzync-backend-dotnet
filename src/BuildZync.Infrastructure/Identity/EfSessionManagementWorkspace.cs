using System.Data;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Current-user session-family operations against the canonical AuthSession mapping.
/// Public HTTP routes remain separately gated by API publication and cookie/CSRF review.
/// </summary>
public sealed class EfSessionManagementWorkspace(BuildZyncDbContext dbContext) : ISessionManagementWorkspace
{
    public async Task<IReadOnlyList<AuthSession>> GetActiveSessionsForUserAsync(
        string canonicalUserId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<AuthSession>()
            .AsNoTracking()
            .Where(session => session.UserId == canonicalUserId
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && session.FamilyExpiresAt > now)
                && session.ExpiresAt > now)
            .ToArrayAsync(cancellationToken);

    public Task<int> RevokeOtherActiveFamiliesAsync(
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) => ExecuteFamilyRevocationAsync(
            """
            WITH revoked_families AS (
                UPDATE auth_sessions
                SET revoked_at = @now
                WHERE user_id = @user_id
                  AND family_id <> @current_family_id
                  AND revoked_at IS NULL
                  AND expires_at > @now
                  AND family_expires_at > @now
                RETURNING family_id
            )
            SELECT COUNT(DISTINCT family_id)::int FROM revoked_families
            """,
            canonicalUserId,
            currentFamilyId,
            now,
            cancellationToken);

    public Task<int> RevokeCurrentFamilyAsync(
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default) => ExecuteFamilyRevocationAsync(
            """
            WITH revoked_families AS (
                UPDATE auth_sessions
                SET revoked_at = @now
                WHERE user_id = @user_id
                  AND family_id = @current_family_id
                  AND revoked_at IS NULL
                  AND family_expires_at > @now
                RETURNING family_id
            )
            SELECT COUNT(DISTINCT family_id)::int FROM revoked_families
            """,
            canonicalUserId,
            currentFamilyId,
            now,
            cancellationToken);

    private async Task<int> ExecuteFamilyRevocationAsync(
        string commandText,
        string canonicalUserId,
        string currentFamilyId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = commandText;
            AddParameter(command, "now", now);
            AddParameter(command, "user_id", canonicalUserId);
            AddParameter(command, "current_family_id", currentFamilyId);
            if (dbContext.Database.CurrentTransaction is { } currentTransaction)
            {
                command.Transaction = currentTransaction.GetDbTransaction();
            }

            var result = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            if (closeConnection)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
