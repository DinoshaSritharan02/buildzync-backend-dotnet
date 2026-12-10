using System.Security.Cryptography;
using System.Text.Json;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Shared;

internal sealed class PrivateProjectInviteRecord
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public string OrgId { get; set; } = string.Empty;
    public string CreatedByUserId { get; set; } = string.Empty;
    public string InviteCode { get; set; } = string.Empty;
    public string? InvitedOwnerEmail { get; set; }
    public string? InvitedOwnerName { get; set; }
    public string? InvitedOwnerPhone { get; set; }
    public decimal RetentionPct { get; set; } = 5.00m;
    public int DefectLiabilityMonths { get; set; } = 12;
    public string? PaymentTermsText { get; set; }
    public string Status { get; set; } = "PendingClaim"; // PendingOwnerLink | PendingClaim | Accepted | Declined | Revoked
    public string? AcceptedByOwnerUserId { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? DeclinedAt { get; set; }
    public string? DeclineReason { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Zero-schema-change persistence and domain linking helpers for Contractor-originated
/// projects connecting into the unified Owner Mobile Workspace &amp; Agreement flow.
/// </summary>
internal static class PrivateProjectLinkingHelper
{
    public const string HistoryKindActive = "CTR_OWNER_INVITE";
    public const string HistoryKindSuperseded = "CTR_INVITE_OLD";
    private static readonly char[] CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static async Task<string> GenerateUniqueInviteCodeAsync(BuildZyncDbContext db, CancellationToken ct)
    {
        var bytes = new byte[6];
        var chars = new char[6];
        for (var attempt = 0; attempt < 12; attempt++)
        {
            RandomNumberGenerator.Fill(bytes);
            for (var i = 0; i < 6; i++)
            {
                chars[i] = CodeAlphabet[bytes[i] % CodeAlphabet.Length];
            }
            var code = $"BZ-{new string(chars)}";
            var exists = await db.Set<ProjectStatusHistory>().AsNoTracking()
                .AnyAsync(x => x.PreviousStatus == HistoryKindActive && x.NewStatus == code, ct);
            if (!exists)
            {
                return code;
            }
        }

        return $"BZ-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    public static string SerializePayload(PrivateProjectInviteRecord record) =>
        JsonSerializer.Serialize(record, JsonOpts);

    public static PrivateProjectInviteRecord? TryDeserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<PrivateProjectInviteRecord>(json, JsonOpts);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task<Dictionary<string, PrivateProjectInviteRecord>> LoadLatestInvitesByProjectAsync(
        BuildZyncDbContext db,
        IReadOnlyCollection<string> projectIds,
        CancellationToken ct)
    {
        if (projectIds.Count == 0) return new Dictionary<string, PrivateProjectInviteRecord>();
        var rows = await db.Set<ProjectStatusHistory>().AsNoTracking()
            .Where(h => projectIds.Contains(h.ProjectId) && h.PreviousStatus == HistoryKindActive)
            .OrderByDescending(h => h.CreatedAt)
            .ToListAsync(ct);

        var result = new Dictionary<string, PrivateProjectInviteRecord>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (result.ContainsKey(row.ProjectId)) continue;
            var parsed = TryDeserialize(row.ReasonOrNotes);
            if (parsed is not null)
            {
                result[row.ProjectId] = parsed;
            }
        }
        return result;
    }

    public static async Task<List<(ProjectStatusHistory Row, PrivateProjectInviteRecord Invite)>> LoadAllActiveInviteRowsAsync(
        BuildZyncDbContext db,
        CancellationToken ct)
    {
        var rows = await db.Set<ProjectStatusHistory>()
            .Where(h => h.PreviousStatus == HistoryKindActive)
            .OrderByDescending(h => h.CreatedAt)
            .ToListAsync(ct);

        var list = new List<(ProjectStatusHistory Row, PrivateProjectInviteRecord Invite)>();
        foreach (var row in rows)
        {
            var parsed = TryDeserialize(row.ReasonOrNotes);
            if (parsed is not null)
            {
                list.Add((row, parsed));
            }
        }
        return list;
    }

    public static async Task<object> BuildOwnerInviteDtoAsync(
        BuildZyncDbContext db,
        PrivateProjectInviteRecord invite,
        Project project,
        CancellationToken ct)
    {
        var org = await db.Organisations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == invite.OrgId, ct);
        var milestones = await db.Set<Milestone>().AsNoTracking()
            .Where(m => m.ProjectId == invite.ProjectId)
            .OrderBy(m => m.SequenceOrder)
            .ToListAsync(ct);

        return new
        {
            id = invite.Id,
            projectId = project.Id,
            projectCode = project.ProjectCode,
            title = project.Title,
            projectType = project.ProjectType,
            location = project.Location,
            district = project.District,
            contractorName = org?.TradingName ?? org?.LegalName ?? "Verified Contractor",
            contractorGrade = org?.CidaGrade ?? "Verified",
            inviteCode = invite.InviteCode,
            invitedOwnerEmail = invite.InvitedOwnerEmail,
            approvedContractMinorUnits = project.ApprovedContractMinorUnits,
            retentionPct = invite.RetentionPct,
            defectLiabilityMonths = invite.DefectLiabilityMonths,
            paymentTermsText = invite.PaymentTermsText,
            startDate = (project.StartDate ?? DateOnly.FromDateTime(project.CreatedAt.UtcDateTime)).ToString("yyyy-MM-dd"),
            expectedCompletionDate = (project.ExpectedCompletionDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(8))).ToString("yyyy-MM-dd"),
            milestonesCount = milestones.Count,
            milestonesPreview = milestones.Take(5).Select(m => new
            {
                title = m.Title,
                plannedAmountMinorUnits = m.PlannedAmountMinorUnits,
                targetDate = m.TargetDate.ToString("yyyy-MM-dd")
            }).ToArray(),
            status = invite.Status,
            expiresAt = invite.ExpiresAt,
            createdAt = invite.CreatedAt
        };
    }

    public static async Task<Agreement> BindOwnerAndActivateAgreementAsync(
        BuildZyncDbContext db,
        ProjectStatusHistory inviteRow,
        PrivateProjectInviteRecord invite,
        Project project,
        User owner,
        DateTimeOffset now,
        CancellationToken ct)
    {
        project.OwnerUserId = owner.Id;
        project.PrivateOwnerLinkStatus = "Linked";
        if (string.IsNullOrWhiteSpace(project.Status) || string.Equals(project.Status, "DRAFT", StringComparison.OrdinalIgnoreCase))
        {
            project.Status = "ACTIVE";
        }
        project.CurrentPhase = "Execution";
        project.UpdatedAt = now;
        project.RowVersion += 1;

        invite.Status = "Accepted";
        invite.AcceptedByOwnerUserId = owner.Id;
        invite.AcceptedAt = now;
        invite.UpdatedAt = now;
        inviteRow.ReasonOrNotes = SerializePayload(invite);

        var existingAgreement = await db.Set<Agreement>()
            .FirstOrDefaultAsync(a => a.ProjectId == project.Id && a.Status != "Cancelled" && a.Status != "Superseded", ct);
        if (existingAgreement is not null)
        {
            return existingAgreement;
        }

        var token = Guid.NewGuid().ToString("N")[..10];
        var roundId = $"tr_ctr_{token}";
        var invId = $"ti_ctr_{token}";
        var quoteId = $"qt_ctr_{token}";
        var agId = $"ag_ctr_{token}";
        var startDate = project.StartDate ?? DateOnly.FromDateTime(now.UtcDateTime);
        var endDate = project.ExpectedCompletionDate ?? startDate.AddMonths(Math.Max(1, project.RequestedHandoverMonths));

        db.Set<TenderRound>().Add(new TenderRound
        {
            Id = roundId,
            ProjectId = project.Id,
            OwnerUserId = owner.Id,
            Kind = "DirectInvitation",
            Status = "Awarded",
            TargetBudgetDisclosed = true,
            ScopeVersion = 1,
            CreatedAt = now
        });

        var invitation = new TenderInvitation
        {
            Id = invId,
            ProjectId = project.Id,
            OrgId = invite.OrgId,
            InvitedByUserId = owner.Id,
            TenderTitle = project.Title,
            TenderRefNo = $"CTR-{project.ProjectCode}",
            Status = "Accepted",
            SubmissionDeadline = startDate,
            SubmittedQuotationId = null,
            CreatedAt = now,
            UpdatedAt = now,
            TenderRoundId = roundId,
            AcceptedAt = now
        };
        db.Set<TenderInvitation>().Add(invitation);
        await db.SaveChangesAsync(ct);

        db.Set<Quotation>().Add(new Quotation
        {
            Id = quoteId,
            TenderInvitationId = invId,
            ProjectId = project.Id,
            OrgId = invite.OrgId,
            SubmittedByUserId = invite.CreatedByUserId,
            QuotationRefNo = $"Q-{project.ProjectCode}-{token[..4].ToUpperInvariant()}",
            TotalBidMinorUnits = project.ApprovedContractMinorUnits,
            ProposedDurationMonths = Math.Max(1, project.RequestedHandoverMonths),
            PaymentTermsText = string.IsNullOrWhiteSpace(invite.PaymentTermsText)
                ? "Milestone progress billing with agreed retention release after Defect Liability Period."
                : invite.PaymentTermsText.Trim(),
            ValidityDays = 30,
            Status = "Selected",
            CreatedAt = now,
            UpdatedAt = now,
            VersionNo = 1,
            ProposedStartDate = startDate,
            EstimatedCompletionDate = endDate,
            SubmittedAt = now
        });
        await db.SaveChangesAsync(ct);

        invitation.SubmittedQuotationId = quoteId;

        var agreement = new Agreement
        {
            Id = agId,
            ProjectId = project.Id,
            QuotationId = quoteId,
            OrgId = invite.OrgId,
            OwnerUserId = owner.Id,
            ContractRefNo = $"AGR-{project.ProjectCode}-{token[..4].ToUpperInvariant()}",
            AgreedContractSumMinorUnits = project.ApprovedContractMinorUnits,
            RetentionPct = invite.RetentionPct,
            DefectLiabilityMonths = invite.DefectLiabilityMonths,
            OwnerSigned = true,
            OwnerSignedAt = now,
            ContractorSigned = true,
            ContractorSignedAt = now,
            ContractDocumentUrl = string.Empty,
            Status = "Active",
            ActivatedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
            AgreementVersion = 1,
            QuotationVersion = 1,
            OwnerConfirmedByUserId = owner.Id,
            ContractorConfirmedByUserId = invite.CreatedByUserId,
            AgreedStartDate = startDate
        };
        db.Set<Agreement>().Add(agreement);

        var hasOwnerThread = await db.Set<ProjectChatThread>()
            .AnyAsync(t => t.ProjectId == project.Id && t.Visibility == "OwnerAndPm", ct);
        if (!hasOwnerThread)
        {
            db.Set<ProjectChatThread>().Add(new ProjectChatThread
            {
                Id = "thr_" + Guid.NewGuid().ToString("N")[..12],
                ProjectId = project.Id,
                ThreadKind = "ProjectGeneral",
                Visibility = "OwnerAndPm",
                CreatedByUserId = invite.CreatedByUserId,
                CreatedAt = now
            });
        }

        db.Set<Notification>().Add(new Notification
        {
            Id = "ntf_" + Guid.NewGuid().ToString("N")[..14],
            RecipientUserId = invite.CreatedByUserId,
            Category = "ProjectLinked",
            Title = "Owner Connected to Project",
            Body = $"{owner.FullName} accepted & connected to {project.Title} ({project.ProjectCode}).",
            DeepLinkRoute = $"/contractor/projects/{project.Id}",
            ProjectId = project.Id,
            SourceEntityType = "Project",
            SourceEntityId = project.Id,
            CreatedAt = now
        });

        return agreement;
    }
}
