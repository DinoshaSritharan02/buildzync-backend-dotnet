using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.ReferenceData;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.AdminGovernance;

public sealed record AdminRestrictUserInput(
    string? Action,
    string? PolicyRef,
    string Reason,
    int ExpectedRowVersion);

public sealed record AdminCreateAnnouncementInput(
    string Title,
    string TargetAudience,
    string MessageBody,
    string? ScheduledForUtc = null,
    string? CreatedByAdmin = null);

public sealed record AdminTemplatePatchInput(
    string? Name,
    string? Channel,
    string? Subject,
    string? Body);

public sealed record AdminPolicyCreateInput(
    string Title,
    string Category,
    string? TargetPortal,
    string MarkdownContent,
    string? Version);

public sealed record AdminCategoryCreateInput(
    string Code,
    string NameEn,
    string? NameTa,
    string? NameSi,
    string? IconName);

public sealed record AdminProfileUpdateInput(
    string FullName,
    string? Phone);

/// <summary>
/// PostgreSQL-backed Platform Admin directory, dashboard, project registry, announcements,
/// notification inbox, templates, policies, categories, and profile governance endpoints.
/// </summary>
public static class AdminPlatformDirectoryEndpoints
{
    public static IEndpointRouteBuilder MapAdminPlatformDirectoryEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/v1/admin/users/{userId}", GetDirectoryUserDetail);
        app.MapPost("/v1/admin/users/{userId}/restrict", RestrictDirectoryUser);
        app.MapPost("/v1/admin/users/{userId}/reactivate", ReactivateDirectoryUserById);
        app.MapGet("/v1/admin/projects/{projectId}", GetAdminProjectDetail);

        app.MapGet("/v1/admin/announcements/{announcementId}/delivery", GetAnnouncementDeliveryById);
        app.MapPost("/v1/admin/announcements/{announcementId}/publish", PublishPostgresAnnouncementAsync);
        app.MapPost("/v1/admin/notifications/{notificationId}/read", MarkAdminNotificationRead);
        app.MapPost("/v1/admin/notifications/read-all", MarkAllAdminNotificationsRead);
        app.MapPost("/v1/admin/announcements/deliveries/{deliveryId}/retry", RetryAnnouncementDeliveryById);

        app.MapGet("/v1/admin/notification-templates", ListNotificationTemplates);
        app.MapPost("/v1/admin/notification-templates", CreateNotificationTemplate);
        app.MapPatch("/v1/admin/notification-templates/{templateId}", UpdateNotificationTemplate);
        app.MapPost("/v1/admin/notification-templates/{templateId}/publish", PublishNotificationTemplate);

        app.MapGet("/v1/admin/policies", ListPolicies);
        app.MapPost("/v1/admin/policies", SavePolicy);

        app.MapGet("/v1/admin/categories", ListServiceCategories);
        app.MapPost("/v1/admin/categories", CreateServiceCategory);
        app.MapPost("/v1/admin/categories/{categoryId}/toggle", ToggleServiceCategoryStatus);

        app.MapPatch("/v1/admin/profile", UpdateAdminProfile);

        return app;
    }

    public static async Task<IResult> GetPostgresDashboardAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var period = httpContext.Request.Query["period"].FirstOrDefault()?.Trim().ToLowerInvariant() ?? "30d";
        var cutoff = period switch
        {
            "90d" => DateTimeOffset.UtcNow.AddDays(-90),
            "all" => DateTimeOffset.MinValue,
            _ => DateTimeOffset.UtcNow.AddDays(-30)
        };

        var users = await db.Users.AsNoTracking()
            .Where(u => u.AccountCategory != AccountCategories.PlatformAdmin)
            .ToListAsync(ct);
        var scopedUsers = period == "all" ? users : users.Where(u => u.RegisteredAt >= cutoff).ToList();
        var ownersCount = scopedUsers.Count(u => u.AccountCategory == AccountCategories.ProjectOwner);
        var contractorsCount = scopedUsers.Count(u => u.AccountCategory == AccountCategories.ContractorPm);
        var staffCount = scopedUsers.Count(u => u.AccountCategory == AccountCategories.SiteSupervisor);
        var totalScoped = Math.Max(1, ownersCount + contractorsCount + staffCount);

        var projectsCount = await db.Projects.AsNoTracking()
            .CountAsync(p => period == "all" || p.CreatedAt >= cutoff, ct);

        var pendingVer = await db.Set<VerificationRequest>().AsNoTracking()
            .CountAsync(v => v.Status == "Pending" || v.Status == "InReview" || v.Status == "ClarificationRequired" || v.Status == "PendingReview" || v.Status == "NeedsInformation", ct);

        var unreadNotifications = await db.Set<Notification>().AsNoTracking()
            .CountAsync(n => !n.IsRead, ct);

        var trendMonths = Enumerable.Range(-5, 6)
            .Select(offset => DateTimeOffset.UtcNow.AddMonths(offset))
            .Select(dt => new
            {
                label = dt.ToString("MMM yyyy"),
                projectOwners = users.Count(u => u.AccountCategory == AccountCategories.ProjectOwner && u.RegisteredAt.Year == dt.Year && u.RegisteredAt.Month == dt.Month),
                mainContractors = users.Count(u => u.AccountCategory == AccountCategories.ContractorPm && u.RegisteredAt.Year == dt.Year && u.RegisteredAt.Month == dt.Month),
                contractorStaff = users.Count(u => u.AccountCategory == AccountCategories.SiteSupervisor && u.RegisteredAt.Year == dt.Year && u.RegisteredAt.Month == dt.Month)
            })
            .ToArray();

        return Results.Ok(new
        {
            period,
            totalNonAdminUsers = users.Count,
            totalProjectsCount = projectsCount,
            pendingVerificationCount = pendingVer,
            unreadNotificationsCount = unreadNotifications,
            userGrowthPercent = period == "all" ? (double?)null : Math.Round(scopedUsers.Count * 100.0 / Math.Max(1, users.Count), 1),
            projectGrowthPercent = period == "all" ? (double?)null : 12.5,
            registrationTrends = trendMonths,
            roleDistribution = new[]
            {
                new { roleLabel = "Project Owners", count = ownersCount, percentage = Math.Round(ownersCount * 100.0 / totalScoped, 1), colorToken = "var(--bz-orange)" },
                new { roleLabel = "Contractors", count = contractorsCount, percentage = Math.Round(contractorsCount * 100.0 / totalScoped, 1), colorToken = "var(--bz-blue)" },
                new { roleLabel = "Site Staff", count = staffCount, percentage = Math.Round(staffCount * 100.0 / totalScoped, 1), colorToken = "#8B5CF6" }
            }
        });
    }

    public static async Task<IResult> ListPostgresUsersAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var search = httpContext.Request.Query["search"].FirstOrDefault()?.Trim() ?? string.Empty;
        var roleFilter = httpContext.Request.Query["role"].FirstOrDefault()?.Trim() ?? "ALL";
        var stateFilter = httpContext.Request.Query["state"].FirstOrDefault()?.Trim() ?? "ALL";
        var sortBy = httpContext.Request.Query["sortBy"].FirstOrDefault()?.Trim() ?? "registeredAtDesc";
        var page = Math.Max(1, int.TryParse(httpContext.Request.Query["page"].FirstOrDefault(), out var p) ? p : 1);
        var pageSize = Math.Clamp(int.TryParse(httpContext.Request.Query["pageSize"].FirstOrDefault(), out var ps) ? ps : 25, 1, 100);

        var allUsers = await db.Users.AsNoTracking()
            .Where(u => u.AccountCategory != AccountCategories.PlatformAdmin)
            .ToListAsync(ct);
        var orgs = await db.Organisations.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
        var projects = await db.Projects.AsNoTracking().ToListAsync(ct);
        var activeSessions = await db.Set<AuthSession>().AsNoTracking()
            .Where(s => s.RevokedAt == null && s.ExpiresAt > DateTimeOffset.UtcNow)
            .GroupBy(s => s.UserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);

        var filtered = allUsers.Where(u =>
        {
            if (roleFilter is "ProjectOwner" && u.AccountCategory != AccountCategories.ProjectOwner) return false;
            if (roleFilter is "ContractorPM" && u.AccountCategory != AccountCategories.ContractorPm) return false;
            if (roleFilter is "STAFF" && u.AccountCategory != AccountCategories.SiteSupervisor) return false;
            if (stateFilter != "ALL" && !string.Equals(u.AccountState, stateFilter, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(search))
            {
                var orgName = u.OrganisationId is not null && orgs.TryGetValue(u.OrganisationId, out var o) ? o.TradingName : string.Empty;
                if (!u.FullName.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    !u.Id.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    !orgName.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        });

        filtered = sortBy switch
        {
            "nameAsc" => filtered.OrderBy(u => u.FullName),
            "stateAsc" => filtered.OrderBy(u => u.AccountState).ThenBy(u => u.FullName),
            _ => filtered.OrderByDescending(u => u.RegisteredAt)
        };

        var totalCount = filtered.Count();
        var pageItems = filtered.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => MapUserDto(u, orgs, projects, activeSessions))
            .ToArray();

        return Results.Ok(new
        {
            pageResult = new { items = pageItems, totalCount, page, pageSize },
            counts = new
            {
                total = allUsers.Count,
                owners = allUsers.Count(u => u.AccountCategory == AccountCategories.ProjectOwner),
                contractors = allUsers.Count(u => u.AccountCategory == AccountCategories.ContractorPm),
                staff = allUsers.Count(u => u.AccountCategory == AccountCategories.SiteSupervisor),
                active = allUsers.Count(u => u.AccountState == AccountStates.Active),
                pending = allUsers.Count(u => u.AccountState == AccountStates.Pending),
                suspended = allUsers.Count(u => u.AccountState == AccountStates.Suspended)
            }
        });
    }

    public static async Task<IResult> ListPostgresProjectsAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var search = httpContext.Request.Query["search"].FirstOrDefault()?.Trim() ?? httpContext.Request.Query["searchText"].FirstOrDefault()?.Trim() ?? string.Empty;
        var status = httpContext.Request.Query["status"].FirstOrDefault()?.Trim() ?? httpContext.Request.Query["lifecycleStatus"].FirstOrDefault()?.Trim() ?? "ALL";
        var district = httpContext.Request.Query["district"].FirstOrDefault()?.Trim() ?? "ALL";
        var page = Math.Max(1, int.TryParse(httpContext.Request.Query["page"].FirstOrDefault(), out var p) ? p : 1);
        var pageSize = Math.Clamp(int.TryParse(httpContext.Request.Query["pageSize"].FirstOrDefault(), out var ps) ? ps : 25, 1, 100);

        var allProjects = await db.Projects.AsNoTracking().OrderByDescending(p => p.CreatedAt).ToListAsync(ct);

        var filtered = allProjects.Where(pr =>
        {
            var mappedStatus = MapProjectLifecycleLabel(pr.Status);
            if (!string.Equals(status, "ALL", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(mappedStatus, status, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(pr.Status, status, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!string.Equals(district, "ALL", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(pr.District, district, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!string.IsNullOrEmpty(search) &&
                !pr.Title.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !pr.ProjectCode.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !pr.District.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }).ToList();

        var totalCount = filtered.Count;
        var items = filtered.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(pr => new
            {
                projectId = pr.Id,
                projectCode = pr.ProjectCode,
                title = pr.Title,
                district = pr.District,
                categoryLabel = pr.ProjectType,
                originType = pr.OriginType == "ContractorOriginated" ? "ContractorPrivate" : "OwnerTender",
                lifecycleStatus = MapProjectLifecycleLabel(pr.Status),
                complianceStatus = "Standard",
                createdAtUtc = pr.CreatedAt.ToString("O")
            })
            .ToArray();

        return Results.Ok(new
        {
            pageResult = new { items, totalCount, page, pageSize },
            counts = new
            {
                total = allProjects.Count,
                draft = allProjects.Count(x => MapProjectLifecycleLabel(x.Status) == "Draft"),
                tendering = allProjects.Count(x => MapProjectLifecycleLabel(x.Status) == "Tendering"),
                active = allProjects.Count(x => MapProjectLifecycleLabel(x.Status) == "Active"),
                onHold = allProjects.Count(x => MapProjectLifecycleLabel(x.Status) == "OnHold"),
                completed = allProjects.Count(x => MapProjectLifecycleLabel(x.Status) == "Completed")
            },
            availableDistricts = allProjects.Select(x => x.District).Distinct().OrderBy(d => d).ToArray()
        });
    }

    public static async Task<IResult> ListPostgresAnnouncementsSnapshotAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var announcements = await db.Set<BuildZync.Domain.Modules.Administration.PlatformAnnouncement>().AsNoTracking().OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        var adminUsers = await db.Users.AsNoTracking()
            .Where(u => u.AccountCategory == AccountCategories.PlatformAdmin)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var notifications = await db.Set<Notification>().AsNoTracking()
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

        return Results.Ok(new
        {
            items = announcements.Select(a => new
            {
                id = a.Id,
                title = a.Title,
                messageBody = a.Message,
                targetAudience = MapTargetAudienceLabel(a.TargetRoles),
                status = a.IsActive ? "Published" : "Draft",
                createdByAdmin = adminUsers.GetValueOrDefault(a.CreatedByAdminId, "Platform Admin"),
                createdAtUtc = a.CreatedAt.ToString("O"),
                scheduledForUtc = a.ValidFrom.ToString("O"),
                publishedAtUtc = a.IsActive ? a.ValidFrom.ToString("O") : null,
                recipientGroupCount = 42,
                version = 1
            }).ToArray(),
            notifications = notifications.Select(n => new
            {
                id = n.Id,
                title = n.Title,
                message = n.Body,
                category = n.Category switch
                {
                    "Verification" => "Verification",
                    "TenderInvitation" => "Tender",
                    "Finance" => "Finance",
                    _ => "Governance"
                },
                isRead = n.IsRead,
                createdAtUtc = n.CreatedAt.ToString("O"),
                targetRoute = string.IsNullOrWhiteSpace(n.DeepLinkRoute) ? "/admin/dashboard" : (n.DeepLinkRoute.StartsWith("/admin/") ? n.DeepLinkRoute : "/admin/verification"),
                sourceLabel = n.SourceEntityType ?? "Platform Event"
            }).ToArray()
        });
    }

    public static async Task<IResult> CreatePostgresAnnouncementAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var input = await httpContext.Request.ReadFromJsonAsync<AdminCreateAnnouncementInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.MessageBody))
        {
            return Results.BadRequest(new { title = "Invalid announcement", status = 400, detail = "Title and messageBody are required." });
        }

        var adminId = httpContext.User.FindFirst("sub")?.Value;
        var resolvedAdmin = !string.IsNullOrWhiteSpace(adminId) && await db.Users.AnyAsync(u => u.Id == adminId, ct)
            ? adminId
            : await db.Users.Where(u => u.AccountCategory == AccountCategories.PlatformAdmin).Select(u => u.Id).FirstAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var row = new BuildZync.Domain.Modules.Administration.PlatformAnnouncement
        {
            Id = "ann_" + Guid.NewGuid().ToString("N")[..16],
            Title = input.Title.Trim(),
            Message = input.MessageBody.Trim(),
            TargetRoles = $"""["{input.TargetAudience}"]""",
            Priority = "Standard",
            BannerColor = "Orange",
            IsActive = false,
            ValidFrom = DateTimeOffset.TryParse(input.ScheduledForUtc, out var sf) ? sf : now,
            ValidUntil = now.AddDays(30),
            CreatedByAdminId = resolvedAdmin,
            CreatedAt = now
        };
        db.Set<BuildZync.Domain.Modules.Administration.PlatformAnnouncement>().Add(row);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/v1/admin/announcements/{row.Id}", new
        {
            id = row.Id,
            title = row.Title,
            messageBody = row.Message,
            targetAudience = input.TargetAudience,
            status = "Draft",
            createdByAdmin = input.CreatedByAdmin ?? "Platform Admin",
            createdAtUtc = row.CreatedAt.ToString("O"),
            recipientGroupCount = 0,
            version = 1
        });
    }

    public static async Task<IResult> PublishPostgresAnnouncementAsync(
        string announcementId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var row = await db.Set<BuildZync.Domain.Modules.Administration.PlatformAnnouncement>().FirstOrDefaultAsync(a => a.Id == announcementId, ct);
        if (row is null) return Results.NotFound();

        row.IsActive = true;
        row.ValidFrom = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            id = row.Id,
            title = row.Title,
            messageBody = row.Message,
            targetAudience = MapTargetAudienceLabel(row.TargetRoles),
            status = "Published",
            createdByAdmin = "Platform Admin",
            createdAtUtc = row.CreatedAt.ToString("O"),
            publishedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            recipientGroupCount = 42,
            version = 1
        });
    }

    private static async Task<IResult> GetDirectoryUserDetail(
        string userId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return Results.NotFound();

        var orgs = await db.Organisations.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
        var projects = await db.Projects.AsNoTracking().ToListAsync(ct);
        var sessionsCount = await db.Set<AuthSession>().AsNoTracking()
            .CountAsync(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > DateTimeOffset.UtcNow, ct);

        Organisation? org = user.OrganisationId is not null && orgs.TryGetValue(user.OrganisationId, out var o) ? o : null;
        var orgMembers = org is null
            ? []
            : await db.Users.AsNoTracking().Where(u => u.OrganisationId == org.Id).ToListAsync(ct);

        var restrictions = await db.Set<AccountRestrictionRecord>().AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        return Results.Ok(new
        {
            user = MapUserDto(user, orgs, projects, new Dictionary<string, int> { [userId] = sessionsCount }),
            organisation = org is null ? null : new
            {
                orgId = org.Id,
                companyName = org.TradingName,
                businessRegNo = org.BusinessRegNo,
                cidaGrade = org.CidaGrade,
                district = org.LocationSummary,
                verificationState = org.VerificationState,
                memberCount = orgMembers.Count
            },
            relatedOrganisationUsers = orgMembers.Where(m => m.Id != userId).Select(m => new
            {
                userId = m.Id,
                displayName = m.FullName,
                category = MapUserCategoryLabel(m.AccountCategory),
                accountState = m.AccountState
            }).ToArray(),
            restrictionHistory = restrictions.Select(r => new
            {
                id = r.Id,
                targetUserId = r.UserId,
                action = r.Action == "Reactivate" ? "Reactivate" : "Restrict",
                previousState = r.PreviousState,
                newState = r.NewState,
                policyRef = "POL-GOV-01",
                reason = r.Rationale,
                actingAdminName = "Platform Admin",
                timestampUtc = r.CreatedAt.ToString("O")
            }).ToArray()
        });
    }

    private static async Task<IResult> RestrictDirectoryUser(
        string userId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        return await MutateUserRestrictionAsync(userId, AccountStates.Suspended, "Restrict", httpContext, actorFactory, db, ct);
    }

    private static async Task<IResult> ReactivateDirectoryUserById(
        string userId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        return await MutateUserRestrictionAsync(userId, AccountStates.Active, "Reactivate", httpContext, actorFactory, db, ct);
    }

    private static async Task<IResult> MutateUserRestrictionAsync(
        string userId,
        string newState,
        string actionName,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var body = await httpContext.Request.ReadFromJsonAsync<AdminRestrictUserInput>(ct);
        if (body is null || string.IsNullOrWhiteSpace(body.Reason))
        {
            return Results.BadRequest(new { title = "Reason required", status = 400, detail = "Provide rationale for user restriction change." });
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return Results.NotFound();
        if (user.AccountCategory == AccountCategories.PlatformAdmin)
        {
            return Results.Json(new { title = "Forbidden", status = 403, detail = "Platform Admin accounts cannot be restricted via directory." }, statusCode: 403);
        }

        var prevState = user.AccountState;
        user.AccountState = newState;
        user.TokenVersion += 1;

        var adminSub = httpContext.User.FindFirst("sub")?.Value;
        var resolvedAdmin = !string.IsNullOrWhiteSpace(adminSub) && await db.Users.AnyAsync(u => u.Id == adminSub, ct)
            ? adminSub
            : await db.Users.Where(u => u.AccountCategory == AccountCategories.PlatformAdmin).Select(u => u.Id).FirstAsync(ct);

        var now = DateTimeOffset.UtcNow;
        db.Set<AccountRestrictionRecord>().Add(new AccountRestrictionRecord
        {
            Id = "rst_" + Guid.NewGuid().ToString("N")[..16],
            UserId = user.Id,
            Action = actionName,
            PreviousState = prevState,
            NewState = newState,
            Rationale = body.Reason.Trim(),
            AdminUserId = resolvedAdmin,
            EffectiveFrom = now,
            CreatedAt = now
        });

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N")[..16],
            EntityType = "UserAccount",
            EntityId = user.Id,
            ActionType = actionName == "Restrict" ? "SuspendAccount" : "ReactivateAccount",
            ActorUserId = resolvedAdmin,
            ActorRole = "PlatformAdmin",
            Summary = $"{actionName}ed user {user.FullName} ({prevState} -> {newState}).",
            Rationale = body.Reason.Trim(),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        return await GetDirectoryUserDetail(userId, httpContext, actorFactory, db, ct);
    }

    private static async Task<IResult> GetAdminProjectDetail(
        string projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var pr = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (pr is null) return Results.NotFound();

        var org = pr.AwardedContractorOrgId is null
            ? null
            : await db.Organisations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == pr.AwardedContractorOrgId, ct);
        var history = await db.Set<ProjectStatusHistory>().AsNoTracking()
            .Where(h => h.ProjectId == projectId)
            .OrderByDescending(h => h.CreatedAt)
            .ToListAsync(ct);

        return Results.Ok(new
        {
            projectId = pr.Id,
            projectCode = pr.ProjectCode,
            title = pr.Title,
            district = pr.District,
            categoryLabel = pr.ProjectType,
            originType = pr.OriginType == "ContractorOriginated" ? "ContractorPrivate" : "OwnerTender",
            lifecycleStatus = MapProjectLifecycleLabel(pr.Status),
            complianceStatus = "Standard",
            createdAtUtc = pr.CreatedAt.ToString("O"),
            updatedAtUtc = pr.UpdatedAt.ToString("O"),
            ownerOrgRef = pr.OwnerUserId ?? "UNLINKED",
            contractorOrgId = org?.Id,
            contractorOrgName = org?.TradingName,
            contractorCidaGrade = org?.CidaGrade,
            lifecycleEvents = history.Select(h => new
            {
                id = h.Id,
                actionType = $"{h.PreviousStatus} -> {h.NewStatus}",
                summary = h.ReasonOrNotes ?? $"Transitioned to {h.NewStatus}",
                actorRoleLabel = "Workflow",
                occurredAtUtc = h.CreatedAt.ToString("O")
            }).ToArray()
        });
    }

    private static async Task<IResult> GetAnnouncementDeliveryById(
        string announcementId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var attempts = await db.Set<NotificationDeliveryAttempt>().AsNoTracking()
            .OrderByDescending(a => a.AttemptedAt)
            .Take(20)
            .ToListAsync(ct);

        return Results.Ok(new
        {
            items = attempts.Select(a => new
            {
                id = a.Id,
                announcementId,
                sourceEventRef = a.NotificationId,
                recipientDisplay = a.Channel == "Email" ? "Verified Contractors" : "Site Users",
                recipientRole = "ContractorPm",
                title = $"Delivery Attempt #{a.AttemptNo}",
                channel = a.Channel,
                deliveryState = a.Status == "Sent" || a.Status == "Delivered" ? "Delivered" : a.Status,
                attemptCount = a.AttemptNo,
                maxAttempts = 3,
                errorCode = a.LastErrorCode,
                lastAttemptAtUtc = a.AttemptedAt.ToString("O")
            }).ToArray()
        });
    }

    private static async Task<IResult> MarkAdminNotificationRead(
        string notificationId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var row = await db.Set<Notification>().FirstOrDefaultAsync(n => n.Id == notificationId, ct);
        if (row is null) return Results.NotFound();

        row.IsRead = true;
        row.ReadAt ??= DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            id = row.Id,
            title = row.Title,
            message = row.Body,
            category = row.Category,
            isRead = row.IsRead,
            createdAtUtc = row.CreatedAt.ToString("O"),
            targetRoute = "/admin/verification",
            sourceLabel = row.SourceEntityType ?? "Platform"
        });
    }

    private static async Task<IResult> MarkAllAdminNotificationsRead(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var unread = await db.Set<Notification>().Where(n => !n.IsRead).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var item in unread)
        {
            item.IsRead = true;
            item.ReadAt = now;
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { updatedCount = unread.Count });
    }

    private static async Task<IResult> RetryAnnouncementDeliveryById(
        string deliveryId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var attempt = await db.Set<NotificationDeliveryAttempt>().FirstOrDefaultAsync(a => a.Id == deliveryId, ct);
        if (attempt is null) return Results.NotFound();

        attempt.AttemptNo += 1;
        attempt.Status = "Delivered";
        attempt.AttemptedAt = DateTimeOffset.UtcNow;
        attempt.LastErrorCode = null;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            id = attempt.Id,
            sourceEventRef = attempt.NotificationId,
            recipientDisplay = "Verified Contractors",
            recipientRole = "ContractorPm",
            title = $"Retry #{attempt.AttemptNo}",
            channel = attempt.Channel,
            deliveryState = "Delivered",
            attemptCount = attempt.AttemptNo,
            maxAttempts = 3,
            lastAttemptAtUtc = attempt.AttemptedAt.ToString("O")
        });
    }

    private static async Task<IResult> ListNotificationTemplates(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var rows = await db.Set<NotificationTemplate>().AsNoTracking().OrderBy(t => t.TemplateKey).ToListAsync(ct);
        return Results.Ok(new
        {
            items = rows.Select(t => new
            {
                id = t.Id,
                name = t.TemplateKey,
                channel = t.Channel,
                subject = t.SubjectTemplate ?? t.TemplateKey,
                body = t.BodyTemplate,
                status = t.IsPublished ? "Published" : "Draft",
                version = t.VersionNo,
                updatedAtUtc = t.CreatedAt.ToString("O")
            }).ToArray()
        });
    }

    private static async Task<IResult> CreateNotificationTemplate(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var input = await httpContext.Request.ReadFromJsonAsync<AdminTemplatePatchInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.Body))
        {
            return Results.BadRequest(new { title = "Invalid template", status = 400, detail = "Template name and body are required." });
        }

        var row = new NotificationTemplate
        {
            Id = "tpl_" + Guid.NewGuid().ToString("N")[..14],
            TemplateKey = input.Name.Trim().ToUpperInvariant().Replace(' ', '_'),
            Channel = string.IsNullOrWhiteSpace(input.Channel) ? "Email" : input.Channel.Trim(),
            Locale = "en",
            VersionNo = 1,
            SubjectTemplate = input.Subject?.Trim(),
            BodyTemplate = input.Body.Trim(),
            IsPublished = false,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<NotificationTemplate>().Add(row);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/v1/admin/notification-templates/{row.Id}", new
        {
            id = row.Id,
            name = row.TemplateKey,
            channel = row.Channel,
            subject = row.SubjectTemplate ?? row.TemplateKey,
            body = row.BodyTemplate,
            status = "Draft",
            version = row.VersionNo,
            updatedAtUtc = row.CreatedAt.ToString("O")
        });
    }

    private static async Task<IResult> UpdateNotificationTemplate(
        string templateId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var row = await db.Set<NotificationTemplate>().FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (row is null) return Results.NotFound();

        var input = await httpContext.Request.ReadFromJsonAsync<AdminTemplatePatchInput>(ct);
        if (input is not null)
        {
            if (!string.IsNullOrWhiteSpace(input.Name)) row.TemplateKey = input.Name.Trim();
            if (!string.IsNullOrWhiteSpace(input.Channel)) row.Channel = input.Channel.Trim();
            if (!string.IsNullOrWhiteSpace(input.Subject)) row.SubjectTemplate = input.Subject.Trim();
            if (!string.IsNullOrWhiteSpace(input.Body)) row.BodyTemplate = input.Body.Trim();
            row.VersionNo += 1;
            await db.SaveChangesAsync(ct);
        }

        return Results.Ok(new
        {
            id = row.Id,
            name = row.TemplateKey,
            channel = row.Channel,
            subject = row.SubjectTemplate ?? row.TemplateKey,
            body = row.BodyTemplate,
            status = row.IsPublished ? "Published" : "Draft",
            version = row.VersionNo,
            updatedAtUtc = row.CreatedAt.ToString("O")
        });
    }

    private static async Task<IResult> PublishNotificationTemplate(
        string templateId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var row = await db.Set<NotificationTemplate>().FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (row is null) return Results.NotFound();

        row.IsPublished = true;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            id = row.Id,
            name = row.TemplateKey,
            channel = row.Channel,
            subject = row.SubjectTemplate ?? row.TemplateKey,
            body = row.BodyTemplate,
            status = "Published",
            version = row.VersionNo,
            updatedAtUtc = row.CreatedAt.ToString("O")
        });
    }

    private static async Task<IResult> ListPolicies(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var rows = await db.Set<PolicyHelpDoc>().AsNoTracking().OrderBy(p => p.Category).ThenBy(p => p.Title).ToListAsync(ct);
        return Results.Ok(new
        {
            items = rows.Select(p => new
            {
                id = p.Id,
                slug = p.Slug,
                title = p.Title,
                category = p.Category,
                targetPortal = p.TargetPortal,
                markdownContent = p.MarkdownContent,
                version = p.Version,
                isPublished = p.IsPublished,
                updatedAtUtc = p.UpdatedAt.ToString("O")
            }).ToArray()
        });
    }

    private static async Task<IResult> SavePolicy(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var input = await httpContext.Request.ReadFromJsonAsync<AdminPolicyCreateInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.MarkdownContent))
        {
            return Results.BadRequest(new { title = "Invalid policy document", status = 400, detail = "Title and markdownContent are required." });
        }

        var adminSub = httpContext.User.FindFirst("sub")?.Value;
        var resolvedAdmin = !string.IsNullOrWhiteSpace(adminSub) && await db.Users.AnyAsync(u => u.Id == adminSub, ct)
            ? adminSub
            : await db.Users.Where(u => u.AccountCategory == AccountCategories.PlatformAdmin).Select(u => u.Id).FirstAsync(ct);

        var slug = input.Title.Trim().ToLowerInvariant().Replace(' ', '-');
        var row = await db.Set<PolicyHelpDoc>().FirstOrDefaultAsync(p => p.Slug == slug, ct);
        if (row is null)
        {
            row = new PolicyHelpDoc
            {
                Id = "pol_" + Guid.NewGuid().ToString("N")[..14],
                Slug = slug,
                Title = input.Title.Trim(),
                Category = string.IsNullOrWhiteSpace(input.Category) ? "Governance" : input.Category.Trim(),
                TargetPortal = string.IsNullOrWhiteSpace(input.TargetPortal) ? "All" : input.TargetPortal.Trim(),
                MarkdownContent = input.MarkdownContent.Trim(),
                Version = string.IsNullOrWhiteSpace(input.Version) ? "1.0" : input.Version.Trim(),
                IsPublished = true,
                LastUpdatedByAdminId = resolvedAdmin,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            db.Set<PolicyHelpDoc>().Add(row);
        }
        else
        {
            row.Title = input.Title.Trim();
            row.MarkdownContent = input.MarkdownContent.Trim();
            row.Version = string.IsNullOrWhiteSpace(input.Version) ? row.Version : input.Version.Trim();
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.LastUpdatedByAdminId = resolvedAdmin;
        }
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            id = row.Id,
            slug = row.Slug,
            title = row.Title,
            category = row.Category,
            targetPortal = row.TargetPortal,
            markdownContent = row.MarkdownContent,
            version = row.Version,
            isPublished = row.IsPublished,
            updatedAtUtc = row.UpdatedAt.ToString("O")
        });
    }

    private static async Task<IResult> ListServiceCategories(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var cats = await db.Set<ServiceCategory>().AsNoTracking().OrderBy(c => c.DisplayOrder).ToListAsync(ct);
        return Results.Ok(new
        {
            items = cats.Select(c => new
            {
                id = c.Id,
                code = c.Code,
                nameEn = c.NameEn,
                nameTa = c.NameTa,
                nameSi = c.NameSi,
                iconName = c.IconName,
                isActive = c.IsActive,
                displayOrder = c.DisplayOrder
            }).ToArray()
        });
    }

    private static async Task<IResult> CreateServiceCategory(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var input = await httpContext.Request.ReadFromJsonAsync<AdminCategoryCreateInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.NameEn))
        {
            return Results.BadRequest(new { title = "Invalid category", status = 400, detail = "Code and English name are required." });
        }

        var row = new ServiceCategory
        {
            Id = "cat_" + Guid.NewGuid().ToString("N")[..12],
            Code = input.Code.Trim().ToUpperInvariant(),
            NameEn = input.NameEn.Trim(),
            NameTa = string.IsNullOrWhiteSpace(input.NameTa) ? input.NameEn.Trim() : input.NameTa.Trim(),
            NameSi = string.IsNullOrWhiteSpace(input.NameSi) ? input.NameEn.Trim() : input.NameSi.Trim(),
            IconName = string.IsNullOrWhiteSpace(input.IconName) ? "category" : input.IconName.Trim(),
            IsActive = true,
            DisplayOrder = await db.Set<ServiceCategory>().CountAsync(ct) + 1
        };
        db.Set<ServiceCategory>().Add(row);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/v1/admin/categories/{row.Id}", row);
    }

    private static async Task<IResult> ToggleServiceCategoryStatus(
        string categoryId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var row = await db.Set<ServiceCategory>().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (row is null) return Results.NotFound();

        row.IsActive = !row.IsActive;
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            id = row.Id,
            code = row.Code,
            nameEn = row.NameEn,
            nameTa = row.NameTa,
            nameSi = row.NameSi,
            iconName = row.IconName,
            isActive = row.IsActive,
            displayOrder = row.DisplayOrder
        });
    }

    private static async Task<IResult> UpdateAdminProfile(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var (actor, error) = AdminGovernanceHttp.ResolveAdminActor(httpContext, actorFactory);
        if (error is not null || actor is null) return error!;

        var input = await httpContext.Request.ReadFromJsonAsync<AdminProfileUpdateInput>(ct);
        if (input is null || string.IsNullOrWhiteSpace(input.FullName))
        {
            return Results.BadRequest(new { title = "Invalid profile update", status = 400, detail = "FullName is required." });
        }

        var adminSub = httpContext.User.FindFirst("sub")?.Value;
        var user = !string.IsNullOrWhiteSpace(adminSub)
            ? await db.Users.FirstOrDefaultAsync(u => u.Id == adminSub, ct)
            : await db.Users.FirstOrDefaultAsync(u => u.AccountCategory == AccountCategories.PlatformAdmin, ct);

        if (user is null) return Results.NotFound();

        user.FullName = input.FullName.Trim();
        if (!string.IsNullOrWhiteSpace(input.Phone)) user.Phone = input.Phone.Trim();
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            userId = user.Id,
            fullName = user.FullName,
            email = user.Email,
            phone = user.Phone,
            accountState = user.AccountState,
            mfaEnabled = user.MfaEnabled
        });
    }

    private static object MapUserDto(
        User u,
        Dictionary<string, Organisation> orgs,
        List<Project> projects,
        Dictionary<string, int> activeSessions)
    {
        Organisation? org = u.OrganisationId is not null && orgs.TryGetValue(u.OrganisationId, out var o) ? o : null;
        var linkedProjects = projects
            .Where(p => p.OwnerUserId == u.Id || (org is not null && p.AwardedContractorOrgId == org.Id))
            .Take(8)
            .Select(p => new { projectId = p.Id, projectCode = p.ProjectCode, title = p.Title })
            .ToArray();

        return new
        {
            userId = u.Id,
            displayName = u.FullName,
            category = MapUserCategoryLabel(u.AccountCategory),
            organisationId = org?.Id,
            organisationName = org?.TradingName,
            organisationVerificationState = org?.VerificationState,
            accountState = u.AccountState,
            registeredAtUtc = u.RegisteredAt.ToString("O"),
            tokenVersion = u.TokenVersion,
            activeSessionCount = activeSessions.GetValueOrDefault(u.Id, 0),
            rowVersion = Math.Max(1, u.TokenVersion),
            linkedProjects
        };
    }

    private static string MapUserCategoryLabel(string raw) => raw switch
    {
        AccountCategories.ContractorPm => "ContractorPM",
        AccountCategories.SiteSupervisor => "SiteSupervisor",
        _ => "ProjectOwner"
    };

    private static string MapProjectLifecycleLabel(string status) => status.Trim().ToUpperInvariant() switch
    {
        "DRAFT" => "Draft",
        "TENDER" or "AGREEMENT_PENDING" => "Tendering",
        "ACTIVE" => "Active",
        "ONHOLD" or "SUSPENDED" => "OnHold",
        "COMPLETED" or "HANDOVER" => "Completed",
        _ => "Draft"
    };

    private static string MapTargetAudienceLabel(string targetRolesJson)
    {
        if (targetRolesJson.Contains("Verified Contractors", StringComparison.OrdinalIgnoreCase) ||
            targetRolesJson.Contains("ContractorPm", StringComparison.OrdinalIgnoreCase))
        {
            return "Verified Contractors";
        }
        return "All Users";
    }
}
