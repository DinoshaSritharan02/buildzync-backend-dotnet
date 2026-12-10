using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence;

/// <summary>
/// Shared helpers for bridging BuildZync PostgreSQL varchar(64) string identifiers
/// and Guid-typed ActiveProject / AdminGovernance domain ports.
/// </summary>
public static class DbIdCodec
{
    public static Guid ToGuid(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return Guid.Empty;
        }

        var trimmed = id.Trim();
        if (Guid.TryParse(trimmed, out var direct))
        {
            return direct;
        }

        var underscoreIndex = trimmed.IndexOf('_');
        if (underscoreIndex > 0 && underscoreIndex < trimmed.Length - 1)
        {
            var suffix = trimmed[(underscoreIndex + 1)..];
            if (Guid.TryParse(suffix, out var prefixed))
            {
                return prefixed;
            }
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        return new Guid(bytes);
    }

    public static string ToDbId(Guid id) => id.ToString("D");

    public static string[] CandidateIds(Guid id, params string[] prefixes)
    {
        var dashed = id.ToString("D");
        var compact = id.ToString("N");
        if (prefixes.Length == 0)
        {
            return [dashed, compact];
        }

        var list = new List<string>(2 + (prefixes.Length * 2)) { dashed, compact };
        foreach (var prefix in prefixes)
        {
            list.Add($"{prefix}_{compact}");
            list.Add($"{prefix}_{dashed}");
        }

        return [.. list];
    }

    public static async Task<string?> ResolveUserIdAsync(
        BuildZyncDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var candidates = CandidateIds(userId, "usr", "adm");
        var direct = await db.Users.AsNoTracking()
            .Where(u => candidates.Contains(u.Id))
            .Select(u => u.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        var allIds = await db.Users.AsNoTracking()
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
        return allIds.FirstOrDefault(id => ToGuid(id) == userId);
    }

    public static async Task<string?> ResolveProjectIdAsync(
        BuildZyncDbContext db,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var candidates = CandidateIds(projectId, "prj");
        var direct = await db.Projects.AsNoTracking()
            .Where(p => candidates.Contains(p.Id))
            .Select(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        var allIds = await db.Projects.AsNoTracking()
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        return allIds.FirstOrDefault(id => ToGuid(id) == projectId);
    }

    public static async Task<string?> ResolveOrgIdAsync(
        BuildZyncDbContext db,
        Guid organisationId,
        CancellationToken cancellationToken)
    {
        var candidates = CandidateIds(organisationId, "org");
        var direct = await db.Organisations.AsNoTracking()
            .Where(o => candidates.Contains(o.Id))
            .Select(o => o.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        var allIds = await db.Organisations.AsNoTracking()
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);
        return allIds.FirstOrDefault(id => ToGuid(id) == organisationId);
    }

    public static async Task<string?> ResolveEntityIdAsync<TEntity>(
        IQueryable<TEntity> query,
        Func<TEntity, string> idSelector,
        Guid targetGuid,
        System.Linq.Expressions.Expression<Func<TEntity, string>> idProjection,
        CancellationToken cancellationToken,
        params string[] prefixes)
        where TEntity : class
    {
        var candidates = CandidateIds(targetGuid, prefixes);
        var ids = await query.AsNoTracking().Select(idProjection).ToListAsync(cancellationToken);
        foreach (var candidate in candidates)
        {
            var match = ids.FirstOrDefault(id => string.Equals(id, candidate, StringComparison.Ordinal));
            if (match is not null)
            {
                return match;
            }
        }

        return ids.FirstOrDefault(id => ToGuid(id) == targetGuid);
    }

    public static ActorRole? MapRole(string? accountCategory)
    {
        if (string.Equals(accountCategory, AccountCategories.ProjectOwner, StringComparison.OrdinalIgnoreCase)
            || string.Equals(accountCategory, "Owner", StringComparison.OrdinalIgnoreCase))
        {
            return ActorRole.ProjectOwner;
        }

        if (string.Equals(accountCategory, AccountCategories.ContractorPm, StringComparison.OrdinalIgnoreCase))
        {
            return ActorRole.ContractorPm;
        }

        if (string.Equals(accountCategory, AccountCategories.SiteSupervisor, StringComparison.OrdinalIgnoreCase))
        {
            return ActorRole.SiteSupervisor;
        }

        if (string.Equals(accountCategory, AccountCategories.PlatformAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return ActorRole.PlatformAdmin;
        }

        return null;
    }

    public static async Task<IReadOnlyList<Guid>> GetAssignedProjectIdsAsync(
        BuildZyncDbContext db,
        string userId,
        string? orgId,
        ActorRole role,
        CancellationToken cancellationToken)
    {
        var projectIds = new HashSet<string>(StringComparer.Ordinal);

        if (role == ActorRole.SiteSupervisor)
        {
            var staffProjects = await db.Set<StaffAssignment>()
                .AsNoTracking()
                .Where(s => s.UserId == userId && s.IsActive && s.RevokedAt == null)
                .Select(s => s.ProjectId)
                .ToListAsync(cancellationToken);
            foreach (var id in staffProjects)
            {
                projectIds.Add(id);
            }

            var taskProjects = await db.Set<BuildZync.Domain.Modules.Execution.ProjectTask>()
                .AsNoTracking()
                .Where(t => t.AssignedToUserId == userId)
                .Select(t => t.ProjectId)
                .ToListAsync(cancellationToken);
            foreach (var id in taskProjects)
            {
                projectIds.Add(id);
            }

            return projectIds.Select(ToGuid).Distinct().ToList();
        }

        var memberProjects = await db.Set<ProjectMembership>()
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == "Active")
            .Select(m => m.ProjectId)
            .ToListAsync(cancellationToken);
        foreach (var id in memberProjects)
        {
            projectIds.Add(id);
        }

        var assignedProjects = await db.Set<StaffAssignment>()
            .AsNoTracking()
            .Where(s => s.UserId == userId && s.IsActive && s.RevokedAt == null)
            .Select(s => s.ProjectId)
            .ToListAsync(cancellationToken);
        foreach (var id in assignedProjects)
        {
            projectIds.Add(id);
        }

        if (role == ActorRole.ProjectOwner)
        {
            var ownedProjects = await db.Projects.AsNoTracking()
                .Where(p => p.OwnerUserId == userId)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);
            foreach (var id in ownedProjects)
            {
                projectIds.Add(id);
            }
        }

        if (role == ActorRole.ContractorPm && !string.IsNullOrWhiteSpace(orgId))
        {
            var awardedProjects = await db.Projects.AsNoTracking()
                .Where(p => p.AwardedContractorOrgId == orgId)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);
            foreach (var id in awardedProjects)
            {
                projectIds.Add(id);
            }
        }

        return projectIds.Select(ToGuid).Distinct().ToList();
    }
}

internal static class EfJson
{
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Web);

    public static T? Deserialize<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Web);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}

internal static class EfWriteHelper
{
    public static void CommitSync(BuildZyncDbContext db, Action applyChanges)
    {
        applyChanges();
        db.SaveChanges();
        db.ChangeTracker.Clear();
    }
}

public sealed class EfProductionActorResolver(
    BuildZyncDbContext db,
    IActiveSessionStateResolver sessionStateResolver) : IProductionActorResolver
{
    public async Task<ActorContext?> ResolveFromSessionAsync(
        string canonicalUserId,
        string sessionFamilyId,
        bool mfaVerified,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(canonicalUserId) || string.IsNullOrWhiteSpace(sessionFamilyId))
        {
            return null;
        }

        var sessionState = await sessionStateResolver.ResolveAsync(canonicalUserId, sessionFamilyId, cancellationToken);
        if (sessionState is null)
        {
            return null;
        }

        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == canonicalUserId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var role = DbIdCodec.MapRole(sessionState.AccountCategory) ?? DbIdCodec.MapRole(user.AccountCategory);
        if (role is null)
        {
            return null;
        }

        var assignedProjectIds = await DbIdCodec.GetAssignedProjectIdsAsync(
            db,
            user.Id,
            user.OrganisationId,
            role.Value,
            cancellationToken);

        Guid? orgGuid = string.IsNullOrWhiteSpace(user.OrganisationId)
            ? null
            : DbIdCodec.ToGuid(user.OrganisationId);

        return new ActorContext(
            UserId: DbIdCodec.ToGuid(user.Id),
            Role: role.Value,
            OrganisationId: orgGuid,
            AssignedProjectIds: assignedProjectIds,
            MfaVerified: mfaVerified);
    }
}
