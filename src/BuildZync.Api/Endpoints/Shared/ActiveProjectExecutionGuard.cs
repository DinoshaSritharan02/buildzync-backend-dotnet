using BuildZync.Domain.Modules.Shared;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Shared;

/// <summary>
/// Shared lifecycle &amp; organisation suspension guard for all active project execution mutations.
/// Enforces single source of truth across Contractor, Supervisor, and Owner endpoints.
/// </summary>
internal static class ActiveProjectExecutionGuard
{
    public static async Task<IResult?> EnsureProjectActiveAsync(
        BuildZyncDbContext db,
        string projectId,
        CancellationToken ct,
        bool allowDuringHandover = true)
    {
        var proj = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Status, p.AwardedContractorOrgId })
            .FirstOrDefaultAsync(ct);

        if (proj is null)
        {
            return null;
        }

        string? orgStatus = null;
        if (!string.IsNullOrWhiteSpace(proj.AwardedContractorOrgId))
        {
            orgStatus = await db.Organisations.AsNoTracking()
                .Where(o => o.Id == proj.AwardedContractorOrgId)
                .Select(o => o.AccountStatus)
                .FirstOrDefaultAsync(ct);
        }

        var (allowed, reason) = ExecutionStatusNormalizer.EvaluateExecutionMutation(
            proj.Status,
            orgStatus,
            allowDuringHandover);

        if (allowed)
        {
            return null;
        }

        var isOrgSuspended = string.Equals(orgStatus, "Suspended", StringComparison.OrdinalIgnoreCase);
        var code = isOrgSuspended ? StatusCodes.Status403Forbidden : StatusCodes.Status409Conflict;
        return Results.Json(
            new
            {
                title = isOrgSuspended ? "Organisation Suspended" : "Execution Blocked",
                status = code,
                error = reason,
                detail = reason
            },
            statusCode: code);
    }
}
