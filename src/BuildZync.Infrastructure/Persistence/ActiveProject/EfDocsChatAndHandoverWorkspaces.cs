using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;
using BuildZync.Domain.Modules.Documents;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Shared;
using Microsoft.EntityFrameworkCore;

using DbDigitalHandover = BuildZync.Domain.Modules.Commercial.DigitalHandover;
using DbDocumentRevision = BuildZync.Domain.Modules.Commercial.DocumentRevision;
using DbFileAsset = BuildZync.Domain.Modules.Administration.FileAsset;
using DbNotification = BuildZync.Domain.Modules.Administration.Notification;
using DbNotificationAttempt = BuildZync.Domain.Modules.Administration.NotificationDeliveryAttempt;
using DbProjectChatMessage = BuildZync.Domain.Modules.Commercial.ProjectChatMessage;
using DbProjectChatThread = BuildZync.Domain.Modules.Commercial.ProjectChatThread;
using DbProjectDocument = BuildZync.Domain.Modules.Commercial.ProjectDocument;

namespace BuildZync.Infrastructure.Persistence.ActiveProject;

public sealed class EfDocumentWorkspace(BuildZyncDbContext db) : IDocumentWorkspace
{
    public async Task<IReadOnlyList<(ProjectDocument Document, DocumentRevision? CurrentRevision)>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        return await ListForProjectAsync(projectId, cancellationToken);
    }

    public async Task<(ProjectDocument Document, IReadOnlyList<DocumentRevision> Revisions)?> GetAsync(
        Guid projectId,
        Guid documentId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(documentId, "doc");
        var docRow = await db.Set<DbProjectDocument>().AsNoTracking()
            .Where(d => d.ProjectId == dbProjectId && candidates.Contains(d.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbProjectDocument>().AsNoTracking()
                .Where(d => d.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(d => DbIdCodec.ToGuid(d.Id) == documentId);

        if (docRow is null)
        {
            return null;
        }

        var revRows = await (from r in db.Set<DbDocumentRevision>().AsNoTracking()
                             join fa in db.Set<DbFileAsset>().AsNoTracking() on r.FileAssetId equals fa.Id into faJoin
                             from fa in faJoin.DefaultIfEmpty()
                             where r.DocumentId == docRow.Id
                             orderby r.CreatedAt
                             select new { Rev = r, Asset = fa })
            .ToListAsync(cancellationToken);

        var revisions = revRows.Select(x => MapRevision(x.Rev, x.Asset)).ToList();
        return (MapDocument(docRow), revisions);
    }

    public async Task<IReadOnlyList<(ProjectDocument Document, DocumentRevision? CurrentRevision)>> ListForProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var docs = await db.Set<DbProjectDocument>().AsNoTracking()
            .Where(d => d.ProjectId == dbProjectId)
            .OrderBy(d => d.DocCode)
            .ToListAsync(cancellationToken);

        var docIds = docs.Select(d => d.Id).ToList();
        var revRows = await (from r in db.Set<DbDocumentRevision>().AsNoTracking()
                             join fa in db.Set<DbFileAsset>().AsNoTracking() on r.FileAssetId equals fa.Id into faJoin
                             from fa in faJoin.DefaultIfEmpty()
                             where docIds.Contains(r.DocumentId)
                             orderby r.CreatedAt
                             select new { Rev = r, Asset = fa })
            .ToListAsync(cancellationToken);

        var revLookup = revRows
            .GroupBy(x => x.Rev.DocumentId)
            .ToDictionary(g => g.Key, g => g.Select(x => MapRevision(x.Rev, x.Asset)).ToList());

        return docs.Select(d =>
        {
            revLookup.TryGetValue(d.Id, out var revs);
            var doc = MapDocument(d);
            var current = revs?
                .OrderByDescending(r => string.Equals(r.RevisionCode, d.CurrentRevision, StringComparison.Ordinal))
                .ThenByDescending(r => r.CreatedAt)
                .FirstOrDefault();
            return (doc, current);
        }).ToList();
    }

    public void Save(ProjectDocument document, IReadOnlyList<DocumentRevision> revisions)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(revisions);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, document.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(document.ProjectId);
            var uploadedBy = DbIdCodec.ResolveUserIdAsync(db, document.UploadedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(document.UploadedByUserId);

            var candidates = DbIdCodec.CandidateIds(document.Id, "doc");
            var existing = db.Set<DbProjectDocument>().FirstOrDefault(d => candidates.Contains(d.Id));
            var dbDocId = existing?.Id ?? DbIdCodec.ToDbId(document.Id);

            if (existing is not null)
            {
                existing.Title = document.Title;
                existing.CurrentRevision = document.CurrentRevisionLabel;
                existing.Status = document.Status.ToString();
                existing.RequiresOwnerAcknowledgement = document.RequiresOwnerAcknowledgement;
                existing.AcknowledgedByOwnerAt = document.AcknowledgedByOwnerAt;
                existing.OwnerPublicationStatus = document.OwnerPublicationStatus.ToString();
                existing.UpdatedAt = document.UpdatedAt;
            }
            else
            {
                db.Set<DbProjectDocument>().Add(new DbProjectDocument
                {
                    Id = dbDocId,
                    ProjectId = projectId,
                    Category = document.Category.ToString(),
                    Title = document.Title,
                    DocCode = document.DocCode,
                    CurrentRevision = document.CurrentRevisionLabel,
                    Status = document.Status.ToString(),
                    UploadedByUserId = uploadedBy,
                    RequiresOwnerAcknowledgement = document.RequiresOwnerAcknowledgement,
                    AcknowledgedByOwnerAt = document.AcknowledgedByOwnerAt,
                    CreatedAt = document.CreatedAt,
                    UpdatedAt = document.UpdatedAt,
                    OwnerPublicationStatus = document.OwnerPublicationStatus.ToString()
                });
            }

            foreach (var rev in revisions)
            {
                var revUploader = DbIdCodec.ResolveUserIdAsync(db, rev.UploadedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                    ?? DbIdCodec.ToDbId(rev.UploadedByUserId);
                var pubBy = rev.PublishedByPmUserId.HasValue
                    ? DbIdCodec.ResolveUserIdAsync(db, rev.PublishedByPmUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                    : null;

                var faId = DbIdCodec.ToDbId(rev.FileAssetId);
                if (!db.Set<DbFileAsset>().Any(f => f.Id == faId))
                {
                    db.Set<DbFileAsset>().Add(new DbFileAsset
                    {
                        Id = faId,
                        ProjectId = projectId,
                        UploadedByUserId = revUploader,
                        ObjectKey = rev.ObjectKey,
                        MimeType = rev.MimeType,
                        SizeBytes = rev.SizeBytes,
                        Sha256 = new string('0', 64),
                        AccessClass = "ContractorPrivate",
                        StorageState = "Active",
                        CreatedAt = rev.CreatedAt
                    });
                }

                var revCandidates = DbIdCodec.CandidateIds(rev.Id, "rev");
                var existingRev = db.Set<DbDocumentRevision>().FirstOrDefault(r => revCandidates.Contains(r.Id));
                if (existingRev is not null)
                {
                    existingRev.ReviewState = rev.ReviewState.ToString();
                    existingRev.PublicationState = rev.PublicationState.ToString();
                    existingRev.PublishedByPmUserId = pubBy;
                    existingRev.PublishedAt = rev.PublishedAt;
                    existingRev.AcknowledgedByOwnerAt = rev.AcknowledgedByOwnerAt;
                }
                else
                {
                    db.Set<DbDocumentRevision>().Add(new DbDocumentRevision
                    {
                        Id = DbIdCodec.ToDbId(rev.Id),
                        DocumentId = dbDocId,
                        ProjectId = projectId,
                        RevisionCode = rev.RevisionCode,
                        FileAssetId = faId,
                        UploadedByUserId = revUploader,
                        ReviewState = rev.ReviewState.ToString(),
                        PublicationState = rev.PublicationState.ToString(),
                        PublishedByPmUserId = pubBy,
                        PublishedAt = rev.PublishedAt,
                        AcknowledgedByOwnerAt = rev.AcknowledgedByOwnerAt,
                        CreatedAt = rev.CreatedAt
                    });
                }
            }
        });
    }

    private static ProjectDocument MapDocument(DbProjectDocument row)
    {
        var category = Enum.TryParse<DocumentCategory>(row.Category, ignoreCase: true, out var cat)
            ? cat
            : default;
        var status = Enum.TryParse<DocumentLifecycleStatus>(row.Status, ignoreCase: true, out var st)
            ? st
            : DocumentLifecycleStatus.Current;
        var pub = Enum.TryParse<OwnerPublicationStatus>(row.OwnerPublicationStatus, ignoreCase: true, out var p)
            ? p
            : OwnerPublicationStatus.Internal;

        return new ProjectDocument(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            Category: category,
            Title: row.Title,
            DocCode: row.DocCode,
            CurrentRevisionLabel: row.CurrentRevision,
            Status: status,
            UploadedByUserId: DbIdCodec.ToGuid(row.UploadedByUserId),
            RequiresOwnerAcknowledgement: row.RequiresOwnerAcknowledgement,
            AcknowledgedByOwnerAt: row.AcknowledgedByOwnerAt,
            OwnerPublicationStatus: pub,
            CreatedAt: row.CreatedAt,
            UpdatedAt: row.UpdatedAt);
    }

    private static DocumentRevision MapRevision(DbDocumentRevision row, DbFileAsset? asset)
    {
        var review = Enum.TryParse<DocumentReviewState>(row.ReviewState, ignoreCase: true, out var rev)
            ? rev
            : default;
        var pub = Enum.TryParse<DocumentPublicationState>(row.PublicationState, ignoreCase: true, out var p)
            ? p
            : DocumentPublicationState.Internal;

        return new DocumentRevision(
            Id: DbIdCodec.ToGuid(row.Id),
            DocumentId: DbIdCodec.ToGuid(row.DocumentId),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            RevisionCode: row.RevisionCode,
            FileAssetId: DbIdCodec.ToGuid(row.FileAssetId),
            ObjectKey: asset?.ObjectKey ?? $"docs/{row.DocumentId}/{row.RevisionCode}",
            MimeType: asset?.MimeType ?? "application/pdf",
            SizeBytes: asset?.SizeBytes ?? 0L,
            UploadedByUserId: DbIdCodec.ToGuid(row.UploadedByUserId),
            ReviewState: review,
            PublicationState: pub,
            PublishedByPmUserId: string.IsNullOrWhiteSpace(row.PublishedByPmUserId)
                ? null
                : DbIdCodec.ToGuid(row.PublishedByPmUserId),
            PublishedAt: row.PublishedAt,
            AcknowledgedByOwnerAt: row.AcknowledgedByOwnerAt,
            CreatedAt: row.CreatedAt);
    }
}

public sealed class EfChatWorkspace(BuildZyncDbContext db) : IChatWorkspace
{
    private sealed record ChatMessageMeta(Guid? RevisesMessageId, int SequenceNo, int RevisionNo);

    public async Task<IReadOnlyList<ProjectChatThread>> ListThreadsAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbProjectChatThread>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(MapThread).ToList();
    }

    public async Task<ProjectChatThread?> GetThreadAsync(
        Guid projectId,
        Guid threadId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(threadId, "thr");
        var row = await db.Set<DbProjectChatThread>().AsNoTracking()
            .Where(t => t.ProjectId == dbProjectId && candidates.Contains(t.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbProjectChatThread>().AsNoTracking()
                .Where(t => t.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(t => DbIdCodec.ToGuid(t.Id) == threadId);

        return row is null ? null : MapThread(row);
    }

    public async Task<IReadOnlyList<ChatThreadMembership>> ListMembershipsAsync(
        Guid threadId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(threadId, "thr");
        var thread = await db.Set<DbProjectChatThread>().AsNoTracking()
            .Where(t => candidates.Contains(t.Id))
            .FirstOrDefaultAsync(cancellationToken);

        if (thread is null)
        {
            return [];
        }

        var memberships = await db.Set<ProjectMembership>().AsNoTracking()
            .Where(m => m.ProjectId == thread.ProjectId && m.Status == "Active")
            .ToListAsync(cancellationToken);

        var result = new List<ChatThreadMembership>();
        foreach (var m in memberships)
        {
            var role = DbIdCodec.MapRole(m.Role);
            if (role is null) continue;
            result.Add(new ChatThreadMembership(
                ThreadId: DbIdCodec.ToGuid(thread.Id),
                ProjectId: DbIdCodec.ToGuid(thread.ProjectId),
                UserId: DbIdCodec.ToGuid(m.UserId),
                Role: role.Value,
                JoinedAt: m.CreatedAt));
        }

        if (result.All(r => r.UserId != DbIdCodec.ToGuid(thread.CreatedByUserId)))
        {
            var creator = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == thread.CreatedByUserId, cancellationToken);
            var creatorRole = DbIdCodec.MapRole(creator?.AccountCategory) ?? ActorRole.ContractorPm;
            result.Add(new ChatThreadMembership(
                ThreadId: DbIdCodec.ToGuid(thread.Id),
                ProjectId: DbIdCodec.ToGuid(thread.ProjectId),
                UserId: DbIdCodec.ToGuid(thread.CreatedByUserId),
                Role: creatorRole,
                JoinedAt: thread.CreatedAt));
        }

        return result;
    }

    public async Task<IReadOnlyList<ProjectChatMessage>> ListMessagesAsync(
        Guid threadId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(threadId, "thr");
        var dbThreadId = await db.Set<DbProjectChatThread>().AsNoTracking()
            .Where(t => candidates.Contains(t.Id))
            .Select(t => t.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? DbIdCodec.ToDbId(threadId);

        var rows = await db.Set<DbProjectChatMessage>().AsNoTracking()
            .Where(m => m.ThreadId == dbThreadId)
            .OrderBy(m => m.SentAt)
            .ToListAsync(cancellationToken);

        var seq = 1;
        return rows.Select(m =>
        {
            var meta = EfJson.Deserialize<ChatMessageMeta>(m.ClientMetaJson)
                ?? (m.ClientMetaJson is null && m.AiTranslationJson is not null
                    ? EfJson.Deserialize<ChatMessageMeta>(m.AiTranslationJson)
                    : null);
            var currentSeq = meta?.SequenceNo > 0 ? meta.SequenceNo : seq;
            seq++;
            return new ProjectChatMessage(
                Id: DbIdCodec.ToGuid(m.Id),
                ThreadId: DbIdCodec.ToGuid(m.ThreadId),
                ProjectId: DbIdCodec.ToGuid(m.ProjectId),
                SenderUserId: DbIdCodec.ToGuid(m.SenderUserId),
                BodyText: m.BodyText,
                SourceLocale: m.SourceLocale,
                AiTranslationJson: m.AiTranslationJson,
                AttachmentFileId: string.IsNullOrWhiteSpace(m.AttachmentFileId) ? null : DbIdCodec.ToGuid(m.AttachmentFileId),
                RevisesMessageId: meta?.RevisesMessageId,
                SequenceNo: currentSeq,
                RevisionNo: meta?.RevisionNo > 0 ? meta.RevisionNo : 1,
                SentAt: m.SentAt);
        }).ToList();
    }

    public void SaveThread(ProjectChatThread thread, ChatThreadMembership membership)
    {
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(membership);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, thread.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(thread.ProjectId);
            var creatorId = DbIdCodec.ResolveUserIdAsync(db, thread.CreatedByUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(thread.CreatedByUserId);

            var dbThreadId = DbIdCodec.ToDbId(thread.Id);
            if (!db.Set<DbProjectChatThread>().Any(t => t.Id == dbThreadId))
            {
                db.Set<DbProjectChatThread>().Add(new DbProjectChatThread
                {
                    Id = dbThreadId,
                    ProjectId = projectId,
                    ThreadKind = thread.ThreadKind.ToString(),
                    Visibility = thread.Visibility.ToString(),
                    CreatedByUserId = creatorId,
                    CreatedAt = thread.CreatedAt
                });
            }

            EnsureMembershipRow(projectId, membership);
        });
    }

    public void SaveMembership(ChatThreadMembership membership)
    {
        ArgumentNullException.ThrowIfNull(membership);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, membership.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(membership.ProjectId);
            EnsureMembershipRow(projectId, membership);
        });
    }

    public void SaveMessage(ProjectChatMessage message, IReadOnlyList<NotificationOutboxEntry> outbox)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(outbox);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, message.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(message.ProjectId);
            var threadCandidates = DbIdCodec.CandidateIds(message.ThreadId, "thr");
            var threadId = db.Set<DbProjectChatThread>().Where(t => threadCandidates.Contains(t.Id)).Select(t => t.Id).FirstOrDefault()
                ?? DbIdCodec.ToDbId(message.ThreadId);
            var senderId = DbIdCodec.ResolveUserIdAsync(db, message.SenderUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(message.SenderUserId);

            string? attachmentId = null;
            if (message.AttachmentFileId.HasValue)
            {
                var faCandidates = DbIdCodec.CandidateIds(message.AttachmentFileId.Value, "fa");
                attachmentId = db.Set<DbFileAsset>().Where(f => faCandidates.Contains(f.Id)).Select(f => f.Id).FirstOrDefault();
            }

            var metaJson = EfJson.Serialize(new ChatMessageMeta(
                message.RevisesMessageId,
                message.SequenceNo,
                message.RevisionNo));

            var msgId = DbIdCodec.ToDbId(message.Id);
            if (!db.Set<DbProjectChatMessage>().Any(m => m.Id == msgId))
            {
                db.Set<DbProjectChatMessage>().Add(new DbProjectChatMessage
                {
                    Id = msgId,
                    ThreadId = threadId,
                    ProjectId = projectId,
                    SenderUserId = senderId,
                    BodyText = message.BodyText,
                    SourceLocale = message.SourceLocale,
                    AiTranslationJson = message.AiTranslationJson,
                    ClientMetaJson = metaJson,
                    AttachmentFileId = attachmentId,
                    SentAt = message.SentAt
                });
            }

            foreach (var entry in outbox)
            {
                SaveOutboxInternal(entry, projectId);
            }
        });
    }

    public async Task<IReadOnlyList<NotificationOutboxEntry>> ListOutboxAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await (from n in db.Set<DbNotification>().AsNoTracking()
                          join a in db.Set<DbNotificationAttempt>().AsNoTracking() on n.Id equals a.NotificationId into attempts
                          from a in attempts.OrderByDescending(x => x.AttemptNo).Take(1).DefaultIfEmpty()
                          where n.ProjectId == dbProjectId && n.Category == "ChatOutbox"
                          orderby n.CreatedAt
                          select new { Notification = n, Attempt = a })
            .ToListAsync(cancellationToken);

        return rows.Select(x => MapOutbox(x.Notification, x.Attempt)).ToList();
    }

    public async Task<NotificationOutboxEntry?> GetOutboxEntryAsync(
        Guid entryId,
        CancellationToken cancellationToken = default)
    {
        var candidates = DbIdCodec.CandidateIds(entryId, "ntf");
        var n = await db.Set<DbNotification>().AsNoTracking()
            .Where(x => candidates.Contains(x.Id) && x.Category == "ChatOutbox")
            .FirstOrDefaultAsync(cancellationToken);

        if (n is null)
        {
            return null;
        }

        var attempt = await db.Set<DbNotificationAttempt>().AsNoTracking()
            .Where(a => a.NotificationId == n.Id)
            .OrderByDescending(a => a.AttemptNo)
            .FirstOrDefaultAsync(cancellationToken);

        return MapOutbox(n, attempt);
    }

    public void SaveOutboxEntry(NotificationOutboxEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, entry.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(entry.ProjectId);
            SaveOutboxInternal(entry, projectId);
        });
    }

    private void SaveOutboxInternal(NotificationOutboxEntry entry, string dbProjectId)
    {
        var recipientId = DbIdCodec.ResolveUserIdAsync(db, entry.RecipientUserId, CancellationToken.None).GetAwaiter().GetResult()
            ?? DbIdCodec.ToDbId(entry.RecipientUserId);
        var notifId = DbIdCodec.ToDbId(entry.Id);
        var existing = db.Set<DbNotification>().FirstOrDefault(n => n.Id == notifId);
        var bodyJson = EfJson.Serialize(new OutboxMeta(
            entry.ThreadId,
            entry.MessageId,
            entry.Channel,
            entry.IdempotencyKey,
            entry.Status,
            entry.AttemptNo,
            entry.LastErrorCode,
            entry.LastAttemptedAt,
            entry.NextRetryAt));

        if (existing is not null)
        {
            existing.Body = bodyJson;
        }
        else
        {
            db.Set<DbNotification>().Add(new DbNotification
            {
                Id = notifId,
                RecipientUserId = recipientId,
                Category = "ChatOutbox",
                Title = entry.IdempotencyKey,
                Body = bodyJson,
                ProjectId = dbProjectId,
                SourceEntityType = "ProjectChatMessage",
                SourceEntityId = DbIdCodec.ToDbId(entry.MessageId),
                CreatedAt = entry.QueuedAt
            });
        }

        if (entry.AttemptNo > 0)
        {
            db.Set<DbNotificationAttempt>().Add(new DbNotificationAttempt
            {
                Id = Guid.NewGuid().ToString("D"),
                NotificationId = notifId,
                Channel = entry.Channel.ToString(),
                AttemptNo = entry.AttemptNo,
                Status = entry.Status.ToString(),
                LastErrorCode = entry.LastErrorCode,
                AttemptedAt = entry.LastAttemptedAt ?? DateTimeOffset.UtcNow,
                NextRetryAt = entry.NextRetryAt
            });
        }
    }

    private void EnsureMembershipRow(string dbProjectId, ChatThreadMembership membership)
    {
        var userId = DbIdCodec.ResolveUserIdAsync(db, membership.UserId, CancellationToken.None).GetAwaiter().GetResult()
            ?? DbIdCodec.ToDbId(membership.UserId);
        var roleName = membership.Role.ToString();
        if (!db.Set<ProjectMembership>().Any(m => m.ProjectId == dbProjectId && m.UserId == userId && m.Role == roleName))
        {
            db.Set<ProjectMembership>().Add(new ProjectMembership
            {
                Id = Guid.NewGuid().ToString("D"),
                ProjectId = dbProjectId,
                UserId = userId,
                Role = roleName,
                Status = "Active",
                CreatedAt = membership.JoinedAt
            });
        }
    }

    private static ProjectChatThread MapThread(DbProjectChatThread row)
    {
        var kind = Enum.TryParse<ChatThreadKind>(row.ThreadKind, ignoreCase: true, out var k)
            ? k
            : default;
        var vis = Enum.TryParse<ChatThreadVisibility>(row.Visibility, ignoreCase: true, out var v)
            ? v
            : default;
        return new ProjectChatThread(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            ThreadKind: kind,
            Visibility: vis,
            CreatedByUserId: DbIdCodec.ToGuid(row.CreatedByUserId),
            CreatedAt: row.CreatedAt);
    }

    private sealed record OutboxMeta(
        Guid ThreadId,
        Guid MessageId,
        NotificationChannel Channel,
        string IdempotencyKey,
        NotificationOutboxStatus Status,
        int AttemptNo,
        string? LastErrorCode,
        DateTimeOffset? LastAttemptedAt,
        DateTimeOffset? NextRetryAt);

    private static NotificationOutboxEntry MapOutbox(DbNotification n, DbNotificationAttempt? attempt)
    {
        var meta = EfJson.Deserialize<OutboxMeta>(n.Body);
        return new NotificationOutboxEntry(
            Id: DbIdCodec.ToGuid(n.Id),
            ProjectId: DbIdCodec.ToGuid(n.ProjectId),
            ThreadId: meta?.ThreadId ?? Guid.Empty,
            MessageId: meta?.MessageId ?? DbIdCodec.ToGuid(n.SourceEntityId),
            RecipientUserId: DbIdCodec.ToGuid(n.RecipientUserId),
            Channel: meta?.Channel ?? NotificationChannel.InApp,
            IdempotencyKey: meta?.IdempotencyKey ?? n.Title,
            Status: meta?.Status ?? NotificationOutboxStatus.Queued,
            AttemptNo: attempt?.AttemptNo ?? meta?.AttemptNo ?? 0,
            LastErrorCode: attempt?.LastErrorCode ?? meta?.LastErrorCode,
            QueuedAt: n.CreatedAt,
            LastAttemptedAt: attempt?.AttemptedAt ?? meta?.LastAttemptedAt,
            NextRetryAt: attempt?.NextRetryAt ?? meta?.NextRetryAt);
    }
}

public sealed class EfHandoverWorkspace(BuildZyncDbContext db) : IHandoverWorkspace
{
    private sealed record HandoverMeta(
        int PackageVersion,
        bool IsFinalLocked,
        long RowVersion,
        IReadOnlyList<HandoverChecklistItem> Checklist,
        IReadOnlyList<HandoverPackageDocument> PrivateDocuments);

    public async Task<IReadOnlyList<DigitalHandover>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return [];
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return [];
        }

        var rows = await db.Set<DbDigitalHandover>().AsNoTracking()
            .Where(h => h.ProjectId == dbProjectId)
            .OrderBy(h => h.CreatedAt)
            .ToListAsync(cancellationToken);

        return rows.Select(MapHandover).ToList();
    }

    public async Task<DigitalHandover?> GetAsync(
        Guid projectId,
        Guid handoverId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            return null;
        }

        var dbProjectId = await DbIdCodec.ResolveProjectIdAsync(db, projectId, cancellationToken);
        if (dbProjectId is null)
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(handoverId, "hnd");
        var row = await db.Set<DbDigitalHandover>().AsNoTracking()
            .Where(h => h.ProjectId == dbProjectId && candidates.Contains(h.Id))
            .FirstOrDefaultAsync(cancellationToken)
            ?? (await db.Set<DbDigitalHandover>().AsNoTracking()
                .Where(h => h.ProjectId == dbProjectId)
                .ToListAsync(cancellationToken))
                .FirstOrDefault(h => DbIdCodec.ToGuid(h.Id) == handoverId);

        return row is null ? null : MapHandover(row);
    }

    public void Save(DigitalHandover package)
    {
        ArgumentNullException.ThrowIfNull(package);

        EfWriteHelper.CommitSync(db, () =>
        {
            var projectId = DbIdCodec.ResolveProjectIdAsync(db, package.ProjectId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(package.ProjectId);
            var pmId = DbIdCodec.ResolveUserIdAsync(db, package.HandedOverByPmUserId, CancellationToken.None).GetAwaiter().GetResult()
                ?? DbIdCodec.ToDbId(package.HandedOverByPmUserId);
            var ownerId = package.AcknowledgedByOwnerUserId.HasValue
                ? DbIdCodec.ResolveUserIdAsync(db, package.AcknowledgedByOwnerUserId.Value, CancellationToken.None).GetAwaiter().GetResult()
                : null;

            string? compAsset = null;
            if (package.CompletionFileAssetId.HasValue)
            {
                var c = DbIdCodec.CandidateIds(package.CompletionFileAssetId.Value, "fa");
                compAsset = db.Set<DbFileAsset>().Where(f => c.Contains(f.Id)).Select(f => f.Id).FirstOrDefault();
                if (compAsset is null)
                {
                    var docMeta = package.PrivateDocuments.FirstOrDefault(d => d.FileAssetId == package.CompletionFileAssetId.Value);
                    compAsset = DbIdCodec.ToDbId(package.CompletionFileAssetId.Value);
                    db.Set<DbFileAsset>().Add(new DbFileAsset
                    {
                        Id = compAsset,
                        ProjectId = projectId,
                        UploadedByUserId = pmId,
                        ObjectKey = docMeta?.ObjectKey ?? $"projects/{projectId}/handover/{compAsset}/completion.pdf",
                        MimeType = docMeta?.MimeType ?? "application/pdf",
                        SizeBytes = docMeta?.SizeBytes ?? 1024,
                        Sha256 = new string('0', 64),
                        AccessClass = "ContractorPrivate",
                        StorageState = "Active",
                        CreatedAt = package.CreatedAt
                    });
                }
            }

            string? warAsset = null;
            if (package.WarrantyFileAssetId.HasValue)
            {
                var c = DbIdCodec.CandidateIds(package.WarrantyFileAssetId.Value, "fa");
                warAsset = db.Set<DbFileAsset>().Where(f => c.Contains(f.Id)).Select(f => f.Id).FirstOrDefault();
                if (warAsset is null)
                {
                    var docMeta = package.PrivateDocuments.FirstOrDefault(d => d.FileAssetId == package.WarrantyFileAssetId.Value);
                    warAsset = DbIdCodec.ToDbId(package.WarrantyFileAssetId.Value);
                    db.Set<DbFileAsset>().Add(new DbFileAsset
                    {
                        Id = warAsset,
                        ProjectId = projectId,
                        UploadedByUserId = pmId,
                        ObjectKey = docMeta?.ObjectKey ?? $"projects/{projectId}/handover/{warAsset}/warranty.pdf",
                        MimeType = docMeta?.MimeType ?? "application/pdf",
                        SizeBytes = docMeta?.SizeBytes ?? 1024,
                        Sha256 = new string('0', 64),
                        AccessClass = "ContractorPrivate",
                        StorageState = "Active",
                        CreatedAt = package.CreatedAt
                    });
                }
            }

            var checklistJson = EfJson.Serialize(package.Checklist);
            var privateDocsJson = EfJson.Serialize(package.PrivateDocuments);

            var candidates = DbIdCodec.CandidateIds(package.Id, "hnd");
            var existing = db.Set<DbDigitalHandover>().FirstOrDefault(h => candidates.Contains(h.Id));
            if (existing is not null)
            {
                existing.Status = package.Status.ToString();
                existing.CompletionFileAssetId = compAsset;
                existing.WarrantyFileAssetId = warAsset;
                existing.KeysHandedOverDate = package.KeysHandedOverDate;
                existing.FinalPaymentCleared = package.FinalPaymentCleared;
                existing.ReturnReason = package.ReturnReason;
                existing.SubmittedAt = package.SubmittedAt;
                existing.AcceptedByOwnerAt = package.AcceptedByOwnerAt;
                existing.AcknowledgedByOwnerUserId = ownerId;
                existing.PackageVersion = package.PackageVersion;
                existing.IsFinalLocked = package.IsFinalLocked;
                existing.RowVersion = package.RowVersion;
                existing.ChecklistJson = checklistJson;
                existing.PrivateDocumentsJson = privateDocsJson;
                return;
            }

            db.Set<DbDigitalHandover>().Add(new DbDigitalHandover
            {
                Id = DbIdCodec.ToDbId(package.Id),
                ProjectId = projectId,
                Status = package.Status.ToString(),
                CompletionFileAssetId = compAsset,
                WarrantyFileAssetId = warAsset,
                KeysHandedOverDate = package.KeysHandedOverDate,
                FinalPaymentCleared = package.FinalPaymentCleared,
                ReturnReason = package.ReturnReason,
                HandedOverByPmUserId = pmId,
                SubmittedAt = package.SubmittedAt,
                AcceptedByOwnerAt = package.AcceptedByOwnerAt,
                AcknowledgedByOwnerUserId = ownerId,
                PackageVersion = package.PackageVersion,
                IsFinalLocked = package.IsFinalLocked,
                RowVersion = package.RowVersion,
                ChecklistJson = checklistJson,
                PrivateDocumentsJson = privateDocsJson,
                CreatedAt = package.CreatedAt
            });
        });
    }

    private static DigitalHandover MapHandover(DbDigitalHandover row)
    {
        var status = ExecutionStatusNormalizer.ParseHandoverStatus(row.Status);
        var checklist = EfJson.Deserialize<IReadOnlyList<HandoverChecklistItem>>(row.ChecklistJson);
        var privateDocs = EfJson.Deserialize<IReadOnlyList<HandoverPackageDocument>>(row.PrivateDocumentsJson);
        var legacyMeta = (checklist is null or { Count: 0 })
            && (privateDocs is null or { Count: 0 })
            && !string.IsNullOrWhiteSpace(row.WarrantyDocsPackUrl)
            && row.WarrantyDocsPackUrl.TrimStart().StartsWith('{')
            ? EfJson.Deserialize<HandoverMeta>(row.WarrantyDocsPackUrl)
            : null;

        return new DigitalHandover(
            Id: DbIdCodec.ToGuid(row.Id),
            ProjectId: DbIdCodec.ToGuid(row.ProjectId),
            Status: status,
            PackageVersion: legacyMeta?.PackageVersion ?? Math.Max(1, row.PackageVersion),
            HandedOverByPmUserId: DbIdCodec.ToGuid(row.HandedOverByPmUserId),
            CompletionFileAssetId: string.IsNullOrWhiteSpace(row.CompletionFileAssetId)
                ? null
                : DbIdCodec.ToGuid(row.CompletionFileAssetId),
            WarrantyFileAssetId: string.IsNullOrWhiteSpace(row.WarrantyFileAssetId)
                ? null
                : DbIdCodec.ToGuid(row.WarrantyFileAssetId),
            KeysHandedOverDate: row.KeysHandedOverDate,
            FinalPaymentCleared: row.FinalPaymentCleared,
            ReturnReason: row.ReturnReason,
            SubmittedAt: row.SubmittedAt,
            AcceptedByOwnerAt: row.AcceptedByOwnerAt,
            AcknowledgedByOwnerUserId: string.IsNullOrWhiteSpace(row.AcknowledgedByOwnerUserId)
                ? null
                : DbIdCodec.ToGuid(row.AcknowledgedByOwnerUserId),
            IsFinalLocked: legacyMeta?.IsFinalLocked ?? (row.IsFinalLocked || status == HandoverStatus.AcceptedCompleted),
            RowVersion: legacyMeta?.RowVersion ?? Math.Max(1L, row.RowVersion),
            CreatedAt: row.CreatedAt,
            Checklist: checklist is { Count: > 0 } ? checklist : (legacyMeta?.Checklist ?? []),
            PrivateDocuments: privateDocs is { Count: > 0 } ? privateDocs : (legacyMeta?.PrivateDocuments ?? []));
    }
}
