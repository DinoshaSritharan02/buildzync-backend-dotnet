using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using Microsoft.EntityFrameworkCore;

using DbPlatformAnnouncement = BuildZync.Domain.Modules.Administration.PlatformAnnouncement;
using DomainPlatformAnnouncement = BuildZync.Domain.Modules.AdminGovernance.PlatformAnnouncement;

namespace BuildZync.Infrastructure.Persistence.AdminGovernance;

public sealed class EfAdminGovernanceWorkspace(BuildZyncDbContext db) : IAdminGovernanceWorkspace
{
    private const string SettingCategory = "AdminOperationalSetting";
    private const string OrgStateEntityType = "OrganisationGovernanceState";
    private const string AnnouncementDeliveryCategory = "AnnouncementDelivery";

    private sealed record AnnouncementPayloadMeta(
        string Body,
        AnnouncementAudienceScope Audience,
        AnnouncementStatus Status,
        int PayloadVersion,
        bool IsPayloadImmutable,
        Guid? ValidatedByUserId,
        DateTimeOffset? ValidatedAt,
        Guid? PublishedByUserId,
        DateTimeOffset? PublishedAt,
        Guid? ModeratedByUserId,
        DateTimeOffset? ModeratedAt,
        string? ModerationReason);

    private sealed record OrgGovernanceMeta(
        OrganisationAccountStatus AccountStatus,
        long RowVersion,
        DateTimeOffset? SuspendedAt,
        string? SuspensionReason,
        DateTimeOffset? ReactivatedAt);

    private sealed record AuditExtraMeta(
        AdminAuditCategory Category,
        Guid ActorUserId,
        Guid? SubjectId,
        int? SubjectVersion);

    private sealed record DeliveryAttemptMeta(
        Guid AnnouncementId,
        int PayloadVersion,
        AnnouncementDeliveryChannel Channel,
        string IdempotencyKey,
        AnnouncementDeliveryStatus Status,
        int AttemptNo,
        string? LastErrorCode,
        DateTimeOffset QueuedAt,
        DateTimeOffset? LastAttemptedAt,
        DateTimeOffset? NextRetryAt);

    public int PendingVerificationCases =>
        db.Set<VerificationRequest>().AsNoTracking()
            .Count(v => v.Status == "Pending"
                || v.Status == "PendingReview"
                || v.Status == "UnderReview"
                || v.Status == "NeedsInformation"
                || v.Status == "Appealed");

    public string ReportingPeriod => DateTimeOffset.UtcNow.ToString("yyyy-MM");

    public async Task<IReadOnlyList<PlatformUserAccount>> ListUsersAsync(
        CancellationToken cancellationToken = default)
    {
        var users = await db.Users.AsNoTracking()
            .OrderBy(u => u.RegisteredAt)
            .ThenBy(u => u.Id)
            .ToListAsync(cancellationToken);

        var orgStates = await db.Organisations.AsNoTracking()
            .ToDictionaryAsync(o => o.Id, o => o.VerificationState, cancellationToken);

        var restrictions = (await db.Set<AccountRestrictionRecord>().AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken))
            .GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => g.First());

        return users.Select(u =>
        {
            string? orgVerification = null;
            if (!string.IsNullOrWhiteSpace(u.OrganisationId))
            {
                orgStates.TryGetValue(u.OrganisationId, out orgVerification);
            }

            restrictions.TryGetValue(u.Id, out var latestRestriction);
            return MapUser(u, orgVerification, latestRestriction);
        }).ToList();
    }

    public async Task<PlatformUserAccount?> GetUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var dbUserId = await DbIdCodec.ResolveUserIdAsync(db, userId, cancellationToken);
        if (dbUserId is null)
        {
            return null;
        }

        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == dbUserId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        string? orgVerification = null;
        if (!string.IsNullOrWhiteSpace(user.OrganisationId))
        {
            orgVerification = await db.Organisations.AsNoTracking()
                .Where(o => o.Id == user.OrganisationId)
                .Select(o => o.VerificationState)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var restriction = await db.Set<AccountRestrictionRecord>().AsNoTracking()
            .Where(r => r.UserId == user.Id)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return MapUser(user, orgVerification, restriction);
    }

    public void SaveUser(PlatformUserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        EfWriteHelper.CommitSync(db, () =>
        {
            var dbUserId = DbIdCodec.ResolveUserIdAsync(db, account.UserId, CancellationToken.None).GetAwaiter().GetResult();
            if (dbUserId is null)
            {
                throw new InvalidOperationException($"User {account.UserId} was not found.");
            }

            var user = db.Users.First(u => u.Id == dbUserId);
            var previousState = user.AccountState;
            var newState = account.AccountStatus switch
            {
                PlatformAccountStatus.Active => AccountStates.Active,
                PlatformAccountStatus.Suspended => AccountStates.Suspended,
                PlatformAccountStatus.Deactivated => AccountStates.Deactivated,
                _ => AccountStates.Pending
            };

            user.AccountState = newState;
            user.TokenVersion = (int)Math.Max(1, account.RowVersion);

            if (!string.Equals(previousState, newState, StringComparison.OrdinalIgnoreCase))
            {
                var adminId = db.Users.AsNoTracking()
                    .Where(u => u.AccountCategory == AccountCategories.PlatformAdmin)
                    .Select(u => u.Id)
                    .FirstOrDefault() ?? user.Id;

                db.Set<AccountRestrictionRecord>().Add(new AccountRestrictionRecord
                {
                    Id = Guid.NewGuid().ToString("D"),
                    UserId = user.Id,
                    Action = account.AccountStatus == PlatformAccountStatus.Suspended ? "Suspend" : "Reactivate",
                    PreviousState = previousState,
                    NewState = newState,
                    Rationale = account.SuspensionReason ?? "Governance status update",
                    AdminUserId = adminId,
                    EffectiveFrom = DateTimeOffset.UtcNow,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        });
    }

    public async Task<IReadOnlyList<PlatformOrganisationAccount>> ListOrganisationsAsync(
        CancellationToken cancellationToken = default)
    {
        var orgs = await db.Organisations.AsNoTracking()
            .OrderBy(o => o.CreatedAt)
            .ThenBy(o => o.Id)
            .ToListAsync(cancellationToken);

        var govEvents = (await db.Set<AuditLogEvent>().AsNoTracking()
            .Where(a => a.EntityType == OrgStateEntityType)
            .OrderByDescending(a => a.OccurredAt)
            .ToListAsync(cancellationToken))
            .GroupBy(a => a.EntityId)
            .ToDictionary(g => g.Key, g => g.First());

        return orgs.Select(o =>
        {
            govEvents.TryGetValue(o.Id, out var evt);
            return MapOrganisation(o, evt);
        }).ToList();
    }

    public async Task<PlatformOrganisationAccount?> GetOrganisationAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        var dbOrgId = await DbIdCodec.ResolveOrgIdAsync(db, organisationId, cancellationToken);
        if (dbOrgId is null)
        {
            return null;
        }

        var org = await db.Organisations.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == dbOrgId, cancellationToken);
        if (org is null)
        {
            return null;
        }

        var evt = await db.Set<AuditLogEvent>().AsNoTracking()
            .Where(a => a.EntityType == OrgStateEntityType && a.EntityId == org.Id)
            .OrderByDescending(a => a.OccurredAt)
            .FirstOrDefaultAsync(cancellationToken);

        return MapOrganisation(org, evt);
    }

    public void SaveOrganisation(PlatformOrganisationAccount organisation)
    {
        ArgumentNullException.ThrowIfNull(organisation);

        EfWriteHelper.CommitSync(db, () =>
        {
            var dbOrgId = DbIdCodec.ResolveOrgIdAsync(db, organisation.OrganisationId, CancellationToken.None).GetAwaiter().GetResult();
            if (dbOrgId is null)
            {
                throw new InvalidOperationException($"Organisation {organisation.OrganisationId} was not found.");
            }

            var org = db.Organisations.First(o => o.Id == dbOrgId);
            org.VerificationState = organisation.VerificationStatus.ToString();
            org.AccountStatus = organisation.AccountStatus.ToString();

            var now = DateTimeOffset.UtcNow;
            if (organisation.AccountStatus == OrganisationAccountStatus.Suspended)
            {
                var orgUserIds = db.Users
                    .Where(u => u.OrganisationId == org.Id)
                    .Select(u => u.Id)
                    .ToList();
                if (orgUserIds.Count > 0)
                {
                    var activeSessions = db.Set<AuthSession>()
                        .Where(s => orgUserIds.Contains(s.UserId) && s.RevokedAt == null)
                        .ToList();
                    foreach (var s in activeSessions)
                    {
                        s.RevokedAt = now;
                    }
                }
            }

            var meta = new OrgGovernanceMeta(
                organisation.AccountStatus,
                organisation.RowVersion,
                organisation.SuspendedAt,
                organisation.SuspensionReason,
                organisation.ReactivatedAt);

            db.Set<AuditLogEvent>().Add(new AuditLogEvent
            {
                Id = Guid.NewGuid().ToString("D"),
                EntityType = OrgStateEntityType,
                EntityId = org.Id,
                ActionType = organisation.AccountStatus.ToString(),
                ActorRole = AccountCategories.PlatformAdmin,
                Summary = $"Organisation {org.TradingName} status {organisation.AccountStatus}",
                Rationale = organisation.SuspensionReason,
                AfterSnapshotJson = EfJson.Serialize(meta),
                OccurredAt = now,
                ActorOrgId = org.Id
            });
        });
    }

    public async Task<IReadOnlyList<AdminProjectRegistryRecord>> ListProjectsAsync(
        CancellationToken cancellationToken = default)
    {
        var projects = await db.Projects.AsNoTracking()
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(cancellationToken);

        return projects.Select(p =>
        {
            var status = Enum.TryParse<ProjectLifecycleStatus>(p.Status, ignoreCase: true, out var parsed)
                ? parsed
                : ProjectLifecycleStatus.Active;
            return new AdminProjectRegistryRecord(
                ProjectId: DbIdCodec.ToGuid(p.Id),
                LifecycleStatus: status,
                District: p.District,
                CreatedAtUtc: p.CreatedAt);
        }).ToList();
    }

    public async Task<IReadOnlyList<DomainPlatformAnnouncement>> ListAnnouncementsAsync(
        CancellationToken cancellationToken = default)
    {
        var rows = await db.Set<DbPlatformAnnouncement>().AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(MapAnnouncement).ToList();
    }

    public async Task<DomainPlatformAnnouncement?> GetAnnouncementAsync(
        Guid announcementId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(announcementId, "ann");
        var row = await db.Set<DbPlatformAnnouncement>().AsNoTracking()
            .Where(a => candidates.Contains(a.Id))
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : MapAnnouncement(row);
    }

    public void SaveAnnouncement(DomainPlatformAnnouncement announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);

        EfWriteHelper.CommitSync(db, () =>
        {
            var adminId = DbIdCodec.ResolveUserIdAsync(db, announcement.CreatedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? db.Users.AsNoTracking().Select(u => u.Id).First();

            var meta = new AnnouncementPayloadMeta(
                announcement.Body,
                announcement.Audience,
                announcement.Status,
                announcement.PayloadVersion,
                announcement.IsPayloadImmutable,
                announcement.ValidatedByUserId,
                announcement.ValidatedAt,
                announcement.PublishedByUserId,
                announcement.PublishedAt,
                announcement.ModeratedByUserId,
                announcement.ModeratedAt,
                announcement.ModerationReason);

            var metaJson = EfJson.Serialize(meta);
            var targetRolesJson = EfJson.Serialize(new[] { announcement.Audience.ToString() });
            var candidates = DbIdCodec.CandidateIds(announcement.Id, "ann");
            var existing = db.Set<DbPlatformAnnouncement>().FirstOrDefault(a => candidates.Contains(a.Id));
            if (existing is not null)
            {
                existing.Title = announcement.Title;
                existing.Message = metaJson;
                existing.TargetRoles = targetRolesJson;
                existing.IsActive = announcement.Status == AnnouncementStatus.Published;
                return;
            }

            db.Set<DbPlatformAnnouncement>().Add(new DbPlatformAnnouncement
            {
                Id = DbIdCodec.ToDbId(announcement.Id),
                Title = announcement.Title,
                Message = metaJson,
                TargetRoles = targetRolesJson,
                Priority = "Standard",
                BannerColor = "Orange",
                IsActive = announcement.Status == AnnouncementStatus.Published,
                ValidFrom = announcement.CreatedAt,
                ValidUntil = announcement.CreatedAt.AddDays(30),
                CreatedByAdminId = adminId,
                CreatedAt = announcement.CreatedAt
            });
        });
    }

    public async Task<IReadOnlyList<AnnouncementDeliveryAttempt>> ListDeliveryAttemptsAsync(
        Guid announcementId,
        CancellationToken cancellationToken = default)
    {
        var annIdStr = DbIdCodec.ToDbId(announcementId);
        var rows = await db.Set<Notification>().AsNoTracking()
            .Where(n => n.Category == AnnouncementDeliveryCategory && n.SourceEntityId == annIdStr)
            .OrderBy(n => n.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(n =>
        {
            var meta = EfJson.Deserialize<DeliveryAttemptMeta>(n.Body);
            return new AnnouncementDeliveryAttempt(
                Id: DbIdCodec.ToGuid(n.Id),
                AnnouncementId: meta?.AnnouncementId ?? announcementId,
                PayloadVersion: meta?.PayloadVersion ?? 1,
                Channel: meta?.Channel ?? AnnouncementDeliveryChannel.InApp,
                IdempotencyKey: meta?.IdempotencyKey ?? n.Title,
                Status: meta?.Status ?? AnnouncementDeliveryStatus.Queued,
                AttemptNo: meta?.AttemptNo ?? 1,
                LastErrorCode: meta?.LastErrorCode,
                QueuedAt: meta?.QueuedAt ?? n.CreatedAt,
                LastAttemptedAt: meta?.LastAttemptedAt,
                NextRetryAt: meta?.NextRetryAt);
        }).ToList();
    }

    public void SaveDeliveryAttempt(AnnouncementDeliveryAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        EfWriteHelper.CommitSync(db, () =>
        {
            var recipientId = db.Users.AsNoTracking()
                .Select(u => u.Id)
                .FirstOrDefault() ?? DbIdCodec.ToDbId(Guid.Empty);

            var metaJson = EfJson.Serialize(new DeliveryAttemptMeta(
                attempt.AnnouncementId,
                attempt.PayloadVersion,
                attempt.Channel,
                attempt.IdempotencyKey,
                attempt.Status,
                attempt.AttemptNo,
                attempt.LastErrorCode,
                attempt.QueuedAt,
                attempt.LastAttemptedAt,
                attempt.NextRetryAt));

            var id = DbIdCodec.ToDbId(attempt.Id);
            var existing = db.Set<Notification>().FirstOrDefault(n => n.Id == id);
            if (existing is not null)
            {
                existing.Body = metaJson;
                return;
            }

            db.Set<Notification>().Add(new Notification
            {
                Id = id,
                RecipientUserId = recipientId,
                Category = AnnouncementDeliveryCategory,
                Title = attempt.IdempotencyKey,
                Body = metaJson,
                SourceEntityType = "PlatformAnnouncement",
                SourceEntityId = DbIdCodec.ToDbId(attempt.AnnouncementId),
                CreatedAt = attempt.QueuedAt
            });
        });
    }

    public async Task<IReadOnlyList<AdminOperationalSetting>> ListSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        var rows = await db.Set<PolicyHelpDoc>().AsNoTracking()
            .Where(d => d.Category == SettingCategory)
            .OrderBy(d => d.Slug)
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => EfJson.Deserialize<AdminOperationalSetting>(r.MarkdownContent))
            .Where(s => s is not null)
            .Cast<AdminOperationalSetting>()
            .ToList();
    }

    public async Task<AdminOperationalSetting?> GetSettingByKeyAsync(
        string settingKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settingKey))
        {
            return null;
        }

        var normalized = settingKey.Trim();
        var row = await db.Set<PolicyHelpDoc>().AsNoTracking()
            .Where(d => d.Category == SettingCategory && d.Slug == normalized)
            .OrderByDescending(d => d.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : EfJson.Deserialize<AdminOperationalSetting>(row.MarkdownContent);
    }

    public void SaveSetting(AdminOperationalSetting setting)
    {
        ArgumentNullException.ThrowIfNull(setting);

        EfWriteHelper.CommitSync(db, () =>
        {
            var adminId = DbIdCodec.ResolveUserIdAsync(db, setting.UpdatedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? db.Users.AsNoTracking().Select(u => u.Id).First();

            var json = EfJson.Serialize(setting);
            var versionTag = $"v{setting.PolicyVersion}.{setting.RowVersion}";
            var existing = db.Set<PolicyHelpDoc>()
                .FirstOrDefault(d => d.Category == SettingCategory && d.Slug == setting.SettingKey);

            if (existing is not null)
            {
                existing.Title = setting.SettingKey;
                existing.MarkdownContent = json;
                existing.Version = versionTag.Length <= 16 ? versionTag : versionTag[..16];
                existing.IsPublished = setting.IsActive;
                existing.LastUpdatedByAdminId = adminId;
                existing.UpdatedAt = setting.UpdatedAt;
                return;
            }

            db.Set<PolicyHelpDoc>().Add(new PolicyHelpDoc
            {
                Id = DbIdCodec.ToDbId(setting.Id),
                Slug = setting.SettingKey,
                Title = setting.SettingKey,
                Category = SettingCategory,
                TargetPortal = "Admin",
                Locale = "en",
                MarkdownContent = json,
                Version = versionTag.Length <= 16 ? versionTag : versionTag[..16],
                IsPublished = setting.IsActive,
                LastUpdatedByAdminId = adminId,
                UpdatedAt = setting.UpdatedAt
            });
        });
    }

    public async Task<IReadOnlyList<AdminAuditEvent>> ListAuditAsync(
        Guid? subjectId = null,
        AdminAuditCategory? category = null,
        CancellationToken cancellationToken = default)
    {
        var rows = await db.Set<AuditLogEvent>().AsNoTracking()
            .Where(a => a.EntityType != OrgStateEntityType)
            .OrderByDescending(a => a.OccurredAt)
            .ToListAsync(cancellationToken);

        var mapped = rows.Select(MapAudit).ToList();

        if (subjectId is Guid sid)
        {
            mapped = mapped.Where(e => e.SubjectId == sid).ToList();
        }

        if (category is AdminAuditCategory cat)
        {
            mapped = mapped.Where(e => e.Category == cat).ToList();
        }

        return mapped;
    }

    public void AppendAudit(AdminAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        EfWriteHelper.CommitSync(db, () =>
        {
            var actorId = DbIdCodec.ResolveUserIdAsync(db, auditEvent.ActorUserId, CancellationToken.None).GetAwaiter().GetResult();
            var extra = EfJson.Serialize(new AuditExtraMeta(
                auditEvent.Category,
                auditEvent.ActorUserId,
                auditEvent.SubjectId,
                auditEvent.SubjectVersion));

            db.Set<AuditLogEvent>().Add(new AuditLogEvent
            {
                Id = DbIdCodec.ToDbId(auditEvent.Id),
                EntityType = auditEvent.Category.ToString(),
                EntityId = auditEvent.SubjectId?.ToString("D") ?? DbIdCodec.ToDbId(auditEvent.Id),
                ActionType = auditEvent.Action,
                ActorUserId = actorId,
                ActorRole = AccountCategories.PlatformAdmin,
                Summary = auditEvent.Summary,
                AfterSnapshotJson = extra,
                OccurredAt = auditEvent.OccurredAt
            });
        });
    }

    private static PlatformUserAccount MapUser(
        User user,
        string? orgVerificationState,
        AccountRestrictionRecord? restriction)
    {
        var role = DbIdCodec.MapRole(user.AccountCategory) ?? ActorRole.ProjectOwner;
        var status = user.AccountState switch
        {
            AccountStates.Active => PlatformAccountStatus.Active,
            AccountStates.Suspended => PlatformAccountStatus.Suspended,
            AccountStates.Deactivated => PlatformAccountStatus.Deactivated,
            _ => PlatformAccountStatus.Pending
        };

        CompanyVerificationStatus? compVer = null;
        if (!string.IsNullOrWhiteSpace(orgVerificationState)
            && Enum.TryParse<CompanyVerificationStatus>(orgVerificationState, ignoreCase: true, out var parsedVer))
        {
            compVer = parsedVer;
        }

        var isSuspended = status == PlatformAccountStatus.Suspended;
        return new PlatformUserAccount(
            UserId: DbIdCodec.ToGuid(user.Id),
            PlatformRole: role,
            AccountStatus: status,
            OrganisationId: string.IsNullOrWhiteSpace(user.OrganisationId) ? null : DbIdCodec.ToGuid(user.OrganisationId),
            CompanyVerificationStatus: compVer,
            RowVersion: Math.Max(1, user.TokenVersion),
            CreatedAt: user.RegisteredAt,
            SuspendedAt: isSuspended ? restriction?.EffectiveFrom : null,
            SuspensionReason: restriction?.Rationale,
            ReactivatedAt: !isSuspended && string.Equals(restriction?.Action, "Reactivate", StringComparison.OrdinalIgnoreCase)
                ? restriction?.EffectiveFrom
                : null);
    }

    private static PlatformOrganisationAccount MapOrganisation(
        Organisation org,
        AuditLogEvent? latestGovEvent)
    {
        var meta = EfJson.Deserialize<OrgGovernanceMeta>(latestGovEvent?.AfterSnapshotJson);
        var ver = Enum.TryParse<CompanyVerificationStatus>(org.VerificationState, ignoreCase: true, out var v)
            ? v
            : CompanyVerificationStatus.PendingReview;

        var status = Enum.TryParse<OrganisationAccountStatus>(org.AccountStatus, ignoreCase: true, out var accStatus)
            ? accStatus
            : (meta?.AccountStatus ?? OrganisationAccountStatus.Active);

        return new PlatformOrganisationAccount(
            OrganisationId: DbIdCodec.ToGuid(org.Id),
            DisplayName: org.TradingName,
            AccountStatus: status,
            VerificationStatus: ver,
            RowVersion: meta?.RowVersion ?? 1L,
            CreatedAt: org.CreatedAt,
            SuspendedAt: meta?.SuspendedAt,
            SuspensionReason: meta?.SuspensionReason,
            ReactivatedAt: meta?.ReactivatedAt);
    }

    private static DomainPlatformAnnouncement MapAnnouncement(DbPlatformAnnouncement row)
    {
        var meta = EfJson.Deserialize<AnnouncementPayloadMeta>(row.Message);
        if (meta is not null)
        {
            return new DomainPlatformAnnouncement(
                Id: DbIdCodec.ToGuid(row.Id),
                Title: row.Title,
                Body: meta.Body,
                Audience: meta.Audience,
                Status: meta.Status,
                PayloadVersion: meta.PayloadVersion,
                IsPayloadImmutable: meta.IsPayloadImmutable,
                CreatedByUserId: DbIdCodec.ToGuid(row.CreatedByAdminId),
                CreatedAt: row.CreatedAt,
                ValidatedByUserId: meta.ValidatedByUserId,
                ValidatedAt: meta.ValidatedAt,
                PublishedByUserId: meta.PublishedByUserId,
                PublishedAt: meta.PublishedAt,
                ModeratedByUserId: meta.ModeratedByUserId,
                ModeratedAt: meta.ModeratedAt,
                ModerationReason: meta.ModerationReason);
        }

        var audience = Enum.TryParse<AnnouncementAudienceScope>(row.TargetRoles, ignoreCase: true, out var aud)
            ? aud
            : default;
        return new DomainPlatformAnnouncement(
            Id: DbIdCodec.ToGuid(row.Id),
            Title: row.Title,
            Body: row.Message,
            Audience: audience,
            Status: row.IsActive ? AnnouncementStatus.Published : AnnouncementStatus.Draft,
            PayloadVersion: 1,
            IsPayloadImmutable: row.IsActive,
            CreatedByUserId: DbIdCodec.ToGuid(row.CreatedByAdminId),
            CreatedAt: row.CreatedAt,
            ValidatedByUserId: null,
            ValidatedAt: null,
            PublishedByUserId: row.IsActive ? DbIdCodec.ToGuid(row.CreatedByAdminId) : null,
            PublishedAt: row.IsActive ? row.CreatedAt : null,
            ModeratedByUserId: null,
            ModeratedAt: null,
            ModerationReason: null);
    }

    private static AdminAuditEvent MapAudit(AuditLogEvent row)
    {
        var meta = EfJson.Deserialize<AuditExtraMeta>(row.AfterSnapshotJson);
        var category = meta?.Category
            ?? (Enum.TryParse<AdminAuditCategory>(row.EntityType, ignoreCase: true, out var cat)
                ? cat
                : default);
        Guid? subjectId = meta?.SubjectId
            ?? (Guid.TryParse(row.EntityId, out var g) ? g : null);

        return new AdminAuditEvent(
            Id: DbIdCodec.ToGuid(row.Id),
            Category: category,
            Action: row.ActionType,
            ActorUserId: meta?.ActorUserId ?? DbIdCodec.ToGuid(row.ActorUserId),
            SubjectId: subjectId,
            SubjectVersion: meta?.SubjectVersion,
            Summary: row.Summary,
            OccurredAt: row.OccurredAt);
    }
}
