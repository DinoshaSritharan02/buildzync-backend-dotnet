using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.Quotations;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record OwnerAttachmentCreateRequest(
    string FileName,
    string MimeType,
    long FileSizeBytes,
    string? Category = null,
    string? FileUrl = null,
    string? Sha256 = null);

public sealed record SavedContractorRequest(string OrganisationId);

public sealed record TenderAddendumCreateRequest(string? NoteText = null, string? Notes = null, string? AttachmentUrl = null);

public sealed record OwnerQuotationRejectRequest(string? Reason = null);

public sealed record TenderClarificationCreateRequest(
    string QuotationId,
    string MessageText,
    string? AttachmentUrl = null);

public sealed record OwnerContractorMatchRequest(
    string? ProjectId = null,
    string? District = null,
    string? ProjectType = null,
    string? ScopeText = null,
    string? CidaGrade = null,
    string? ClientOwnerUserId = null,
    string? ClientOrganisationId = null);

public sealed record OwnerScopeDraftAiRequest(
    string? ProjectId = null,
    string? ProjectType = null,
    string? District = null,
    string? Location = null,
    string? OwnerDescription = null,
    IReadOnlyList<string>? WorkAreas = null,
    IReadOnlyList<string>? Preferences = null,
    string? TimelineNote = null,
    string? TargetBudgetSummary = null,
    string? ClientOwnerUserId = null,
    string? Locale = null);
    string? ClientOwnerUserId = null);

public sealed record OwnerBudgetSanityAiRequest(
    string? ProjectId = null,
    string? ProjectType = null,
    string? District = null,
    string? ScopeNote = null,
    string? TargetBudgetMinorUnits = null,
    string? ClientOwnerUserId = null);

public sealed record CompanyVaultIngestRequest(
    string? FileAssetId = null,
    string? DocumentTitle = null,
    string? DocType = null,
    string? MimeType = null,
    string? ClientOrganisationId = null);

public sealed record CompanyVaultQueryRequest(
    string? Question = null,
    IReadOnlyList<string>? PermittedSourceIds = null,
    int? MaxCitations = null,
    string? ClientOrganisationId = null);

public sealed record CompanyBoqEstimateRequest(
    string? Assumptions = null,
    string? Quantity = null,
    string? RateMinorUnits = null,
    string? ClientOrganisationId = null,
    string? InvitationId = null,
    string? DrawingUrl = null);

public static class M2CoreEndpoints
{
    public const bool RoutesPublished = true;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapM2CoreEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // M2-01 Owner drafts list & scope document attachments
        endpoints.MapGet("/v1/owner/projects", ListOwnerProjects).RequireAuthorization();
        endpoints.MapPost("/v1/owner/projects/{projectId}/mark-tender-ready", MarkProjectTenderReady).RequireAuthorization();
        endpoints.MapGet("/v1/projects/{projectId}/status-history", GetProjectStatusHistory).RequireAuthorization();
        endpoints.MapGet("/v1/owner/projects/{projectId}/attachments", ListProjectAttachments).RequireAuthorization();
        endpoints.MapPost("/v1/owner/projects/{projectId}/attachments", AddProjectAttachment).RequireAuthorization();
        endpoints.MapDelete("/v1/owner/projects/{projectId}/attachments/{attachmentId}", DeleteProjectAttachment).RequireAuthorization();

        // M2-02 Public contractor profile detail & Owner saved contractors
        endpoints.MapGet("/v1/public/contractors/{organisationId}", ReadPublicContractor);
        endpoints.MapGet("/v1/owner/saved-contractors", ListSavedContractors).RequireAuthorization();
        endpoints.MapPost("/v1/owner/saved-contractors", SaveContractor).RequireAuthorization();
        endpoints.MapDelete("/v1/owner/saved-contractors/{organisationId}", RemoveSavedContractor).RequireAuthorization();

        // M2-02 & M2-03 Private invitations, owner tracking, addenda, cancellations, contractor inbox & tender files
        endpoints.MapPost("/v1/owner/projects/{projectId}/tenders", IssuePrivateTender).RequireAuthorization();
        endpoints.MapGet("/v1/owner/projects/{projectId}/tenders", ReadOwnerTenders).RequireAuthorization();
        endpoints.MapGet("/v1/owner/tenders", ListAllOwnerTenders).RequireAuthorization();
        endpoints.MapPost("/v1/owner/tenders/{tenderId}/cancel", CancelOwnerTenderRound).RequireAuthorization();
        endpoints.MapPost("/v1/owner/projects/{projectId}/tenders/cancel", CancelOwnerProjectTenderRound).RequireAuthorization();
        endpoints.MapPost("/v1/owner/tenders/{tenderId}/invitations/{invitationId}/cancel", CancelSingleInvitation).RequireAuthorization();
        endpoints.MapPost("/v1/owner/projects/{projectId}/tenders/{tenderId}/invitations/{invitationId}/withdraw", CancelSingleInvitationByProject).RequireAuthorization();
        endpoints.MapPost("/v1/owner/tenders/{tenderId}/addenda", PublishAddendum).RequireAuthorization();
        endpoints.MapGet("/v1/tenders/{tenderId}/addenda", ListTenderAddenda).RequireAuthorization();

        endpoints.MapGet("/v1/contractor/tenders", ListContractorTenders).RequireAuthorization();
        endpoints.MapGet("/v1/contractor/tenders/{tenderId}", ReadContractorTender).RequireAuthorization();
        endpoints.MapGet("/v1/contractor/tenders/{tenderId}/documents/{documentId}", ReadContractorSharedDocument).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/tenders/{tenderId}/acknowledge-addendum", AcknowledgeAddendum).RequireAuthorization();

        // M2-04 & M2-05 Quotations (create, edit, submit, revise, read BOQ lines), Owner quote views & clarifications
        endpoints.MapPost("/v1/contractor/tenders/{tenderId}/quotes", CreateQuotation).RequireAuthorization();
        endpoints.MapGet("/v1/contractor/tenders/{tenderId}/quotes", ListContractorQuotesForInvitation).RequireAuthorization();
        endpoints.MapPatch("/v1/contractor/quotations/{quotationId}", EditQuotationDraft).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/quotations/{quotationId}/submit", SubmitQuotation).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/quotations/{quotationId}/revisions", ReviseQuotation).RequireAuthorization();
        endpoints.MapGet("/v1/quotations/{quotationId}/boq-lines", ReadQuotationLines).RequireAuthorization();
        endpoints.MapGet("/v1/owner/projects/{projectId}/tenders/{tenderId}/quotes", ListOwnerSubmittedQuotes).RequireAuthorization();
        endpoints.MapGet("/v1/owner/projects/{projectId}/quotes", ListOwnerProjectQuotes).RequireAuthorization();
        endpoints.MapGet("/v1/owner/quotations/{quotationId}", ReadOwnerSubmittedQuote).RequireAuthorization();
        endpoints.MapPost("/v1/owner/quotations/{quotationId}/reject", RejectSubmittedQuote).RequireAuthorization();
        endpoints.MapGet("/v1/tender-clarifications", ListClarificationsByQuery).RequireAuthorization();
        endpoints.MapGet("/v1/tender-clarifications/{quotationId}", ListClarifications).RequireAuthorization();
        endpoints.MapPost("/v1/tender-clarifications", PostClarification).RequireAuthorization();

        // M2-11 & M2-12 Owner advisory AI & Company AI Vault / BOQ estimator
        endpoints.MapPost("/v1/owner/ai/contractor-match", AdvisoryMatchContractors).RequireAuthorization();
        endpoints.MapPost("/v1/owner/ai/match-contractors", AdvisoryMatchContractors).RequireAuthorization();
        endpoints.MapPost("/v1/owner/ai/scope-draft", AdvisoryDraftScope).RequireAuthorization();
        endpoints.MapPost("/v1/owner/ai/budget-sanity", AdvisoryBudgetSanity).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/ai-vault/ingest", VaultIngestDocument).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/ai-vault/query", VaultQuery).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/projects/{projectId}/ai-estimator/generate-boq", VaultGenerateBoq).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> ListOwnerProjects(
        HttpContext http,
        OwnerDraftApplicationService drafts,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var (gate, projects) = await drafts.ListForOwnerAsync(resolved.Actor, cancellationToken);
        if (!gate.Succeeded)
        {
            return ProblemResult(gate.Failure, http.TraceIdentifier);
        }

        var statusFilter = http.Request.Query["status"].FirstOrDefault()?.Trim();
        if (string.Equals(statusFilter, "DRAFT", StringComparison.OrdinalIgnoreCase))
        {
            var draftItems = projects
                .Where(p => string.Equals(p.Status, OwnerDraftRules.StoredDraftStatus, StringComparison.Ordinal))
                .Select(M2ResponseMaps.Project)
                .ToArray();
            return JsonResult(StatusCodes.Status200OK, new { items = draftItems });
        }

        return await OwnerWorkspaceEndpoints.BuildOwnerProjectsResultAsync(resolved.Actor!, db, statusFilter, cancellationToken);
        return JsonResult(StatusCodes.Status200OK, new { items = projects.Select(M2ResponseMaps.Project).ToArray() });
    }

    private static async Task<IResult> ListProjectAttachments(
        string projectId,
        HttpContext http,
        OwnerDraftApplicationService drafts,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var read = await drafts.ReadAsync(resolved.Actor, projectId, cancellationToken);
        if (!read.Succeeded || read.Project is null)
        {
            return ProblemResult(read.Failure, http.TraceIdentifier);
        }

        var items = await db.Set<ProjectAttachment>()
            .AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .OrderByDescending(a => a.CreatedAt)
            .ToArrayAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new { items });
    }

    private static async Task<IResult> AddProjectAttachment(
        string projectId,
        HttpContext http,
        OwnerDraftApplicationService drafts,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var read = await drafts.ReadAsync(resolved.Actor, projectId, cancellationToken);
        if (!read.Succeeded || read.Project is null || resolved.Actor is null)
        {
            return ProblemResult(read.Failure, http.TraceIdentifier);
        }

        var (ok, req) = await ReadJsonAsync<OwnerAttachmentCreateRequest>(http.Request, cancellationToken);
        if (!ok || req is null || string.IsNullOrWhiteSpace(req.FileName) || string.IsNullOrWhiteSpace(req.MimeType) || req.FileSizeBytes < 0)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "Valid fileName, mimeType, and non-negative fileSizeBytes are required.");
        }

        var now = DateTimeOffset.UtcNow;
        var assetId = "ast_" + Guid.NewGuid().ToString("N");
        var sha = !string.IsNullOrWhiteSpace(req.Sha256) && req.Sha256.Trim().Length == 64
            ? req.Sha256.Trim().ToLowerInvariant()
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{projectId}:{req.FileName}:{now.UtcTicks}"))).ToLowerInvariant();

        var asset = new FileAsset
        {
            Id = assetId,
            ProjectId = projectId,
            OrgId = null,
            UploadedByUserId = resolved.Actor.UserId,
            ObjectKey = $"projects/{projectId}/scope/{assetId}/{req.FileName.Trim()}",
            MimeType = req.MimeType.Trim(),
            SizeBytes = req.FileSizeBytes,
            Sha256 = sha,
            AccessClass = "ProjectPrivate",
            StorageState = "Stored",
            CreatedAt = now
        };
        var attachment = new ProjectAttachment
        {
            Id = "att_" + Guid.NewGuid().ToString("N"),
            ProjectId = projectId,
            UploaderUserId = resolved.Actor.UserId,
            FileName = req.FileName.Trim(),
            FileUrl = null,
            FileSizeBytes = req.FileSizeBytes,
            MimeType = req.MimeType.Trim(),
            Category = string.IsNullOrWhiteSpace(req.Category) ? "ScopeDocument" : req.Category.Trim(),
            CreatedAt = now,
            FileAssetId = assetId
        };

        db.Set<FileAsset>().Add(asset);
        db.Set<ProjectAttachment>().Add(attachment);
        await db.SaveChangesAsync(cancellationToken);

        return JsonResult(StatusCodes.Status201Created, attachment);
    }

    private static async Task<IResult> DeleteProjectAttachment(
        string projectId,
        string attachmentId,
        HttpContext http,
        OwnerDraftApplicationService drafts,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var read = await drafts.ReadAsync(resolved.Actor, projectId, cancellationToken);
        if (!read.Succeeded || read.Project is null)
        {
            return ProblemResult(read.Failure, http.TraceIdentifier);
        }

        var attachment = await db.Set<ProjectAttachment>()
            .FirstOrDefaultAsync(a => a.Id == attachmentId, cancellationToken);
        if (attachment is null)
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var inspect = drafts.InspectScopeDocument(resolved.Actor, read.Project, attachment);
        if (!inspect.Succeeded)
        {
            return ProblemResult(inspect.Failure, http.TraceIdentifier);
        }

        var sharedInTender = await db.Set<TenderInvitationDocument>()
            .AsNoTracking()
            .AnyAsync(doc => doc.ProjectAttachmentId == attachmentId && doc.RevokedAt == null, cancellationToken);
        if (sharedInTender)
        {
            return ProblemResult("transition-rejected", http.TraceIdentifier, "Cannot delete an attachment currently shared in an active tender.");
        }

        db.Set<ProjectAttachment>().Remove(attachment);
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ReadPublicContractor(
        string organisationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var org = await db.Organisations.AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == organisationId, cancellationToken);
        if (org is null || !PrivateInvitationRules.IsEligible(org, DateOnly.FromDateTime(DateTime.UtcNow)))
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var card = PrivateInvitationRules.Search([org], new ContractorDirectoryFilter(null, null, null), DateOnly.FromDateTime(DateTime.UtcNow))
            .Directory?.SingleOrDefault();
        if (card is null)
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var portfolio = await db.Set<OrganisationPortfolioItem>()
            .AsNoTracking()
            .Where(item => item.OrgId == org.Id)
            .OrderBy(item => item.Id)
            .ToArrayAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new { contractor = card, portfolio });
    }

    private static async Task<IResult> ListSavedContractors(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var items = await db.Set<OwnerSavedContractor>()
            .AsNoTracking()
            .Where(row => row.OwnerUserId == resolved.Actor.UserId)
            .OrderByDescending(row => row.SavedAt)
            .ToArrayAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new { items });
    }

    private static async Task<IResult> SaveContractor(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<SavedContractorRequest>(http.Request, cancellationToken);
        if (!ok || req is null || string.IsNullOrWhiteSpace(req.OrganisationId))
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier);
        }

        var org = await db.Organisations.AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == req.OrganisationId.Trim(), cancellationToken);
        if (org is null || !PrivateInvitationRules.IsEligible(org, DateOnly.FromDateTime(DateTime.UtcNow)))
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var existing = await db.Set<OwnerSavedContractor>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.OwnerUserId == resolved.Actor.UserId && s.OrgId == org.Id, cancellationToken);
        if (existing is not null)
        {
            return JsonResult(StatusCodes.Status200OK, existing);
        }

        var saved = new OwnerSavedContractor
        {
            Id = "sav_" + Guid.NewGuid().ToString("N"),
            OwnerUserId = resolved.Actor.UserId,
            OrgId = org.Id,
            SavedAt = DateTimeOffset.UtcNow
        };
        db.Set<OwnerSavedContractor>().Add(saved);
        await db.SaveChangesAsync(cancellationToken);
        return JsonResult(StatusCodes.Status201Created, saved);
    }

    private static async Task<IResult> RemoveSavedContractor(
        string organisationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        await db.Set<OwnerSavedContractor>()
            .Where(s => s.OwnerUserId == resolved.Actor.UserId && s.OrgId == organisationId)
            .ExecuteDeleteAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> IssuePrivateTender(
        string projectId,
        HttpContext http,
        PrivateInvitationApplicationService service,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<TenderIssueRequest>(http.Request, cancellationToken);
        if (!ok) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var mapped = M2RequestMaps.Issue(projectId, req);
        if (!mapped.Accepted) return ProblemResult(mapped.Failure, http.TraceIdentifier);

        var outcome = await service.IssueAsync(resolved.Actor, mapped.Value!, cancellationToken);
        if (!outcome.Succeeded || outcome.Round is null || outcome.Invitations is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        // Share any project attachments associated with the project onto the newly issued invitations
        var attachments = await db.Set<ProjectAttachment>()
            .AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .ToArrayAsync(cancellationToken);
        if (attachments.Length > 0)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var invitation in outcome.Invitations)
            {
                foreach (var attachment in attachments)
                {
                    db.Set<TenderInvitationDocument>().Add(new TenderInvitationDocument
                    {
                        Id = "tid_" + Guid.NewGuid().ToString("N"),
                        TenderInvitationId = invitation.Id,
                        ProjectAttachmentId = attachment.Id,
                        SharedAt = now,
                        CreatedByUserId = resolved.Actor.UserId
                    });
                }
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        return JsonResult(StatusCodes.Status201Created, M2ResponseMaps.Round(outcome.Round, outcome.Invitations));
    }

    private static async Task<IResult> ReadOwnerTenders(
        string projectId,
        HttpContext http,
        PrivateInvitationApplicationService service,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.ReadForOwnerAsync(resolved.Actor, projectId, cancellationToken);
        if (!outcome.Succeeded || outcome.Invitations is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var rounds = await db.Set<TenderRound>()
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .OrderByDescending(r => r.CreatedAt)
            .ToArrayAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new
        {
            projectId,
            rounds,
            invitations = outcome.Invitations.Select(M2ResponseMaps.Invitation).ToArray()
        });
    }

    private static async Task<IResult> CancelOwnerTenderRound(
        string tenderId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var round = await db.Set<TenderRound>().FirstOrDefaultAsync(r => r.Id == tenderId, cancellationToken);
        if (round is null || !string.Equals(round.OwnerUserId, resolved.Actor.UserId, StringComparison.Ordinal))
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var activeAgreement = await db.Set<Agreement>().AsNoTracking()
            .AnyAsync(a => a.ProjectId == round.ProjectId && a.OwnerSigned && a.ContractorSigned, cancellationToken);
        if (activeAgreement)
        {
            return ProblemResult("transition-rejected", http.TraceIdentifier, "Cannot cancel a tender after mutual agreement confirmation.");
        }

        var now = DateTimeOffset.UtcNow;
        round.Status = "Cancelled";
        var invitations = await db.Set<TenderInvitation>()
            .Where(i => i.TenderRoundId == tenderId && (i.Status == InvitationStatuses.Invited || i.Status == "Accepted"))
            .ToListAsync(cancellationToken);
        foreach (var inv in invitations)
        {
            inv.Status = "Cancelled";
            inv.UpdatedAt = now;
        }
        await db.SaveChangesAsync(cancellationToken);
        return JsonResult(StatusCodes.Status200OK, M2ResponseMaps.Round(round, invitations));
    }

    private static async Task<IResult> CancelSingleInvitation(
        string tenderId,
        string invitationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var invitation = await db.Set<TenderInvitation>()
            .FirstOrDefaultAsync(i => i.Id == invitationId && i.TenderRoundId == tenderId, cancellationToken);
        if (invitation is null || !string.Equals(invitation.InvitedByUserId, resolved.Actor.UserId, StringComparison.Ordinal))
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        if (invitation.Status is "Declined" or "Expired" or "Cancelled")
        {
            return ProblemResult("invalid-transition", http.TraceIdentifier);
        }

        invitation.Status = "Cancelled";
        invitation.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return JsonResult(StatusCodes.Status200OK, M2ResponseMaps.Invitation(invitation));
    }

    private static async Task<IResult> PublishAddendum(
        string tenderId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var round = await db.Set<TenderRound>().FirstOrDefaultAsync(r => r.Id == tenderId, cancellationToken);
        if (round is null || !string.Equals(round.OwnerUserId, resolved.Actor.UserId, StringComparison.Ordinal))
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var (ok, req) = await ReadJsonAsync<TenderAddendumCreateRequest>(http.Request, cancellationToken);
        var resolvedNoteText = (!string.IsNullOrWhiteSpace(req?.NoteText) ? req!.NoteText : req?.Notes)?.Trim();
        if (!ok || req is null || string.IsNullOrWhiteSpace(resolvedNoteText))
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier);
        }

        round.ScopeVersion += 1;
        var addendum = new TenderAddendumNote
        {
            Id = "add_" + Guid.NewGuid().ToString("N"),
            ProjectId = round.ProjectId,
            TenderRoundId = round.Id,
            AuthorUserId = resolved.Actor.UserId,
            NoteText = resolvedNoteText,
            AttachmentUrl = req.AttachmentUrl,
            VersionNo = round.ScopeVersion,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Set<TenderAddendumNote>().Add(addendum);
        await db.SaveChangesAsync(cancellationToken);
        return JsonResult(StatusCodes.Status201Created, addendum);
    }

    private static async Task<IResult> ListContractorTenders(
        HttpContext http,
        PrivateInvitationApplicationService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.ListOwnAsync(resolved.Actor, cancellationToken);
        if (!outcome.Succeeded || outcome.Invitations is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        return JsonResult(StatusCodes.Status200OK, new { items = outcome.Invitations.Select(M2ResponseMaps.Invitation).ToArray() });
    }

    private static async Task<IResult> ReadContractorTender(
        string tenderId,
        HttpContext http,
        PrivateInvitationApplicationService service,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.ReadOwnAsync(resolved.Actor, tenderId, cancellationToken);
        if (!outcome.Succeeded || outcome.Invitations is null || outcome.Invitations.Count != 1)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var invitation = outcome.Invitations[0];
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == invitation.ProjectId, cancellationToken);
        var round = await db.Set<TenderRound>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == invitation.TenderRoundId, cancellationToken);
        var documents = await db.Set<TenderInvitationDocument>()
            .AsNoTracking()
            .Where(d => d.TenderInvitationId == invitation.Id && d.RevokedAt == null)
            .Join(
                db.Set<ProjectAttachment>().AsNoTracking(),
                d => d.ProjectAttachmentId,
                a => a.Id,
                (d, a) => new
                {
                    documentId = d.Id,
                    d.ProjectAttachmentId,
                    a.FileName,
                    a.MimeType,
                    a.FileSizeBytes,
                    d.SharedAt
                })
            .ToArrayAsync(cancellationToken);
        var addenda = await db.Set<TenderAddendumNote>()
            .AsNoTracking()
            .Where(a => a.TenderRoundId == invitation.TenderRoundId)
            .OrderByDescending(a => a.VersionNo)
            .ToArrayAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new
        {
            invitation = M2ResponseMaps.Invitation(invitation),
            project = project is null ? null : new
            {
                project.Id,
                project.Title,
                project.District,
                project.Location,
                project.ProjectType,
                baselineBudgetMinorUnits = round is { TargetBudgetDisclosed: true }
                    ? project.BaselineBudgetMinorUnits?.ToString(CultureInfo.InvariantCulture)
                    : null
            },
            scopeVersion = round?.ScopeVersion ?? 1,
            documents,
            addenda
        });
    }

    private static async Task<IResult> ReadContractorSharedDocument(
        string tenderId,
        string documentId,
        HttpContext http,
        PrivateInvitationApplicationService service,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.ReadSharedDocumentAsync(resolved.Actor, tenderId, documentId, cancellationToken);
        if (!outcome.Succeeded || outcome.Document is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var attachment = await db.Set<ProjectAttachment>()
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == outcome.Document.ProjectAttachmentId, cancellationToken);
        return JsonResult(StatusCodes.Status200OK, new
        {
            outcome.Document.DocumentId,
            outcome.Document.InvitationId,
            outcome.Document.ProjectAttachmentId,
            attachment?.FileName,
            attachment?.MimeType,
            attachment?.FileSizeBytes
        });
    }

    private static async Task<IResult> AcknowledgeAddendum(
        string tenderId,
        HttpContext http,
        PrivateInvitationApplicationService service,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var read = await service.ReadOwnAsync(resolved.Actor, tenderId, cancellationToken);
        if (!read.Succeeded || read.Invitations is null || read.Invitations.Count != 1 || resolved.Actor is null)
        {
            return ProblemResult(read.Failure, http.TraceIdentifier);
        }

        var invitation = read.Invitations[0];
        var round = await db.Set<TenderRound>().AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == invitation.TenderRoundId, cancellationToken);

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = nameof(TenderInvitation),
            EntityId = invitation.Id,
            ActionType = "AddendumAcknowledged",
            ActorUserId = resolved.Actor.UserId,
            ActorRole = resolved.Actor.Role.ToString(),
            ActorOrgId = invitation.OrgId,
            ProjectId = invitation.ProjectId,
            Summary = $"Acknowledged tender addendum scope version {round?.ScopeVersion ?? 1}.",
            OccurredAt = DateTimeOffset.UtcNow,
            RequestId = http.TraceIdentifier
        });
        await db.SaveChangesAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new
        {
            invitationId = invitation.Id,
            acknowledgedScopeVersion = round?.ScopeVersion ?? 1
        });
    }

    private static async Task<IResult> CreateQuotation(
        string tenderId,
        HttpContext http,
        QuotationApplicationService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.ContractorPm) return ProblemResult("wrong-role", http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<QuotationWriteRequest>(http.Request, cancellationToken);
        if (!ok) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var mapped = M2RequestMaps.Quotation(tenderId, req);
        if (!mapped.Accepted) return ProblemResult(mapped.Failure, http.TraceIdentifier);

        var outcome = await service.CreateAsync(resolved.Actor, mapped.Value!, cancellationToken);
        if (!outcome.Succeeded || outcome.Quotation is null || outcome.Lines is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var dto = M2ResponseMaps.Quotation(outcome.Quotation, outcome.Lines);
        return JsonResult(StatusCodes.Status201Created, dto, dto.ETag);
    }

    private static async Task<IResult> ListContractorQuotesForInvitation(
        string tenderId,
        HttpContext http,
        QuotationApplicationService service,
        IQuotationStore quoteStore,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.ListOwnAsync(resolved.Actor, tenderId, cancellationToken);
        if (!outcome.Succeeded || outcome.History is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var items = new List<QuotationDetail>(outcome.History.Count);
        foreach (var quotation in outcome.History)
        {
            var lines = await quoteStore.ListLinesAsync(quotation.Id, cancellationToken);
            items.Add(M2ResponseMaps.Quotation(quotation, lines));
        }

        return JsonResult(StatusCodes.Status200OK, new { items });
        return JsonResult(StatusCodes.Status200OK, new
        {
            items = outcome.History.Select(q => M2ResponseMaps.Quotation(q, [])).ToArray()
        });
    }

    private static async Task<IResult> EditQuotationDraft(
        string quotationId,
        HttpContext http,
        QuotationApplicationService service,
        IQuotationStore quoteStore,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.ContractorPm) return ProblemResult("wrong-role", http.TraceIdentifier);

        var precondition = M2Preconditions.ParseIfMatch(http.Request.Headers.IfMatch.ToString());
        if (!precondition.Succeeded) return ProblemResult(precondition.Failure, http.TraceIdentifier);

        var existing = await quoteStore.FindQuotationAsync(quotationId, cancellationToken);
        if (existing is null) return ProblemResult("not-found", http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<QuotationWriteRequest>(http.Request, cancellationToken);
        if (!ok) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var mapped = M2RequestMaps.Quotation(existing.TenderInvitationId, req);
        if (!mapped.Accepted) return ProblemResult(mapped.Failure, http.TraceIdentifier);

        var outcome = await service.ReplaceDraftAsync(resolved.Actor, quotationId, mapped.Value!, precondition.RowVersion, cancellationToken);
        if (!outcome.Succeeded || outcome.Quotation is null || outcome.Lines is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var dto = M2ResponseMaps.Quotation(outcome.Quotation, outcome.Lines);
        return JsonResult(StatusCodes.Status200OK, dto, dto.ETag);
    }

    private static async Task<IResult> SubmitQuotation(
        string quotationId,
        HttpContext http,
        QuotationApplicationService service,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.ContractorPm) return ProblemResult("wrong-role", http.TraceIdentifier);

        var precondition = M2Preconditions.ParseIfMatch(http.Request.Headers.IfMatch.ToString());
        if (!precondition.Succeeded) return ProblemResult(precondition.Failure, http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<TenderAcceptRequest>(http.Request, cancellationToken);
        if (!ok) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var outcome = await service.SubmitAsync(resolved.Actor, quotationId, precondition.RowVersion, req?.OrganisationId, cancellationToken);
        if (!outcome.Succeeded || outcome.Quotation is null || outcome.Lines is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = nameof(Quotation),
            EntityId = outcome.Quotation.Id,
            ActionType = "QuotationSubmitted",
            ActorUserId = resolved.Actor.UserId,
            ActorRole = resolved.Actor.Role.ToString(),
            ActorOrgId = outcome.Quotation.OrgId,
            ProjectId = outcome.Quotation.ProjectId,
            Summary = $"Submitted quotation version {outcome.Quotation.VersionNo}.",
            OccurredAt = DateTimeOffset.UtcNow,
            RequestId = http.TraceIdentifier
        });
        await db.SaveChangesAsync(cancellationToken);

        var dto = M2ResponseMaps.Quotation(outcome.Quotation, outcome.Lines);
        return JsonResult(StatusCodes.Status200OK, dto, dto.ETag);
    }

    private static async Task<IResult> ReviseQuotation(
        string quotationId,
        HttpContext http,
        QuotationApplicationService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.ContractorPm) return ProblemResult("wrong-role", http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<TenderAcceptRequest>(http.Request, cancellationToken);
        if (!ok) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var outcome = await service.ReviseAsync(resolved.Actor, quotationId, req?.OrganisationId, cancellationToken);
        if (!outcome.Succeeded || outcome.Quotation is null || outcome.Lines is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var dto = M2ResponseMaps.Quotation(outcome.Quotation, outcome.Lines);
        return JsonResult(StatusCodes.Status201Created, dto, dto.ETag);
    }

    private static async Task<IResult> ReadQuotationLines(
        string quotationId,
        HttpContext http,
        QuotationApplicationService quoteService,
        OwnerQuoteComparisonService comparisonService,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);

        if (resolved.Actor.Role == ActorRole.Owner)
        {
            var ownerOutcome = await comparisonService.ReadSubmittedAsync(resolved.Actor, quotationId, null, cancellationToken);
            if (!ownerOutcome.Succeeded || ownerOutcome.Detail is null)
            {
                return ProblemResult(ownerOutcome.Failure, http.TraceIdentifier);
            }
            return JsonResult(StatusCodes.Status200OK, ownerOutcome.Detail);
        }

        var outcome = await quoteService.ReadAsync(resolved.Actor, quotationId, cancellationToken);
        if (!outcome.Succeeded || outcome.Quotation is null || outcome.Lines is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        var contractorDto = M2ResponseMaps.Quotation(outcome.Quotation, outcome.Lines);
        return JsonResult(StatusCodes.Status200OK, contractorDto, contractorDto.ETag);
    }

    private static async Task<IResult> ListOwnerSubmittedQuotes(
        string projectId,
        string tenderId,
        HttpContext http,
        OwnerQuoteComparisonService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.CompareAsync(resolved.Actor, projectId, null, cancellationToken);
        var mapped = M2ResponseMaps.Comparison(outcome, tenderId);
        if (!mapped.Accepted)
        {
            return ProblemResult(mapped.Failure, http.TraceIdentifier);
        }

        return JsonResult(StatusCodes.Status200OK, mapped.Value!);
    }

    private static async Task<IResult> ReadOwnerSubmittedQuote(
        string quotationId,
        HttpContext http,
        OwnerQuoteComparisonService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.ReadSubmittedAsync(resolved.Actor, quotationId, null, cancellationToken);
        if (!outcome.Succeeded || outcome.Detail is null)
        {
            return ProblemResult(outcome.Failure, http.TraceIdentifier);
        }

        return JsonResult(StatusCodes.Status200OK, outcome.Detail);
    }

    private static async Task<IResult> ListClarifications(
        string quotationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);

        var (authorized, quote, _) = await ResolveClarificationAccessAsync(resolved.Actor, quotationId, db, cancellationToken);
        if (!authorized || quote is null) return ProblemResult("not-found", http.TraceIdentifier);

        var items = await db.Set<QuotationClarification>()
            .AsNoTracking()
            .Where(c => c.QuotationId == quotationId)
            .OrderBy(c => c.SentAt)
            .ToArrayAsync(cancellationToken);
        return JsonResult(StatusCodes.Status200OK, new { items });
    }

    private static async Task<IResult> PostClarification(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<TenderClarificationCreateRequest>(http.Request, cancellationToken);
        if (!ok || req is null || string.IsNullOrWhiteSpace(req.QuotationId) || string.IsNullOrWhiteSpace(req.MessageText))
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier);
        }

        var (authorized, quote, recipientUserId) = await ResolveClarificationAccessAsync(resolved.Actor, req.QuotationId, db, cancellationToken);
        if (!authorized || quote is null || recipientUserId is null)
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var message = new QuotationClarification
        {
            Id = "clr_" + Guid.NewGuid().ToString("N"),
            QuotationId = quote.Id,
            SenderUserId = resolved.Actor.UserId,
            RecipientUserId = recipientUserId,
            MessageText = req.MessageText.Trim(),
            AttachmentUrl = req.AttachmentUrl,
            SentAt = DateTimeOffset.UtcNow
        };
        db.Set<QuotationClarification>().Add(message);
        await db.SaveChangesAsync(cancellationToken);
        return JsonResult(StatusCodes.Status201Created, message);
    }

    private static async Task<IResult> AdvisoryMatchContractors(
        HttpContext http,
        OwnerAdvisoryService advisory,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var (ok, req) = await ReadJsonAsync<OwnerContractorMatchRequest>(http.Request, cancellationToken);
        if (!ok || req is null) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var result = await advisory.MatchAsync(
            resolved.Actor,
            new MatchInput(req.ProjectId, req.District, req.ProjectType, req.ScopeText, req.CidaGrade, req.ClientOwnerUserId, req.ClientOrganisationId),
            quota: null,
            cancellationToken);
        return AdvisoryOutcomeToResult(result.Succeeded, result.Failure, result, http.TraceIdentifier);
    }

    private static async Task<IResult> AdvisoryDraftScope(
        HttpContext http,
        OwnerAdvisoryService advisory,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var (ok, req) = await ReadJsonAsync<OwnerScopeDraftAiRequest>(http.Request, cancellationToken);
        if (!ok || req is null) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var result = await advisory.DraftScopeAsync(
            resolved.Actor,
            new ScopeDraftInput(
                req.ProjectId,
                req.ProjectType,
                req.District,
                req.Location,
                req.OwnerDescription,
                req.WorkAreas,
                req.Preferences,
                req.TimelineNote,
                req.Locale,
                req.TargetBudgetSummary,
                req.ClientOwnerUserId),
            quota: null,
            cancellationToken);
        return AdvisoryOutcomeToResult(result.Succeeded, result.Failure, result, http.TraceIdentifier);
    }

    private static async Task<IResult> AdvisoryBudgetSanity(
        HttpContext http,
        OwnerAdvisoryService advisory,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var (ok, req) = await ReadJsonAsync<OwnerBudgetSanityAiRequest>(http.Request, cancellationToken);
        if (!ok || req is null) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var result = await advisory.ReviewBudgetAsync(
            resolved.Actor,
            new BudgetSanityInput(req.ProjectId, req.ProjectType, req.District, req.ScopeNote, req.TargetBudgetMinorUnits, req.ClientOwnerUserId),
            quota: null,
            cancellationToken);
        return AdvisoryOutcomeToResult(result.Succeeded, result.Failure, result, http.TraceIdentifier);
    }

    private static async Task<IResult> VaultIngestDocument(
        HttpContext http,
        CompanyVaultService vaultService,
        ICompanyVaultStore vaultStore,
        IInvitationClock clock,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);

        var (ok, req) = await ReadJsonAsync<CompanyVaultIngestRequest>(http.Request, cancellationToken);
        if (!ok || req is null) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var now = clock.UtcNow;
        var invitationActor = new InvitationActor(
            resolved.Actor.UserId,
            resolved.Actor.Role switch
            {
                ActorRole.Owner => BuildZync.Domain.Modules.Identity.AccountCategories.ProjectOwner,
                ActorRole.ContractorPm => BuildZync.Domain.Modules.Identity.AccountCategories.ContractorPm,
                ActorRole.SiteSupervisor => BuildZync.Domain.Modules.Identity.AccountCategories.SiteSupervisor,
                ActorRole.PlatformAdmin => BuildZync.Domain.Modules.Identity.AccountCategories.PlatformAdmin,
                _ => "Unknown"
            },
            true);
        var memberships = await vaultStore.ListMembershipsAsync(resolved.Actor.UserId, cancellationToken);
        var activeOrgIds = PrivateInvitationRules.ActivePmOrgIds(resolved.Actor.UserId, memberships);
        var orgEntity = activeOrgIds.Count == 1
            ? await vaultStore.FindOrganisationAsync(activeOrgIds[0], cancellationToken)
            : null;
        if (!CompanyVaultRules.TryResolveOrg(
                invitationActor,
                memberships,
                orgEntity is null ? [] : [orgEntity],
                req.ClientOrganisationId,
                DateOnly.FromDateTime(now.UtcDateTime),
                out var resolvedOrgId,
                out var orgFailure,
                out var orgMessage))
        {
            return AdvisoryOutcomeToResult(false, orgFailure, VaultIngestOutcome.Fail(orgFailure!, orgMessage!), http.TraceIdentifier);
        }

        // Ensure an Active CompanyAiVault row exists for eligible organisations before PlanIngestionAsync runs.
        var vault = await db.Set<CompanyAiVault>()
            .FirstOrDefaultAsync(v => v.OrgId == resolvedOrgId && v.Status == "Active", cancellationToken);
        var result = await vaultService.PlanIngestionAsync(
            resolved.Actor,
            new VaultIngestInput(req.FileAssetId, req.DocumentTitle, req.DocType, req.MimeType, req.ClientOrganisationId),
            cancellationToken);
        if (!result.Succeeded || result.Plan is null)
        {
            return AdvisoryOutcomeToResult(false, result.Failure, result, http.TraceIdentifier);
        }

        // Persist company knowledge doc inside the resolved company vault (create vault if missing for org)
        var now = DateTimeOffset.UtcNow;
        var vault = await db.Set<CompanyAiVault>()
            .FirstOrDefaultAsync(v => v.OrgId == result.Plan.OrgId && v.Status == "Active", cancellationToken);
        if (vault is null)
        {
            vault = new CompanyAiVault
            {
                Id = "vlt_" + resolvedOrgId,
                OrgId = resolvedOrgId!,
                Id = result.Plan.VaultId,
                OrgId = result.Plan.OrgId,
                VaultName = "Company Knowledge Vault",
                Status = "Active",
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Set<CompanyAiVault>().Add(vault);
            await db.SaveChangesAsync(cancellationToken);
        }

        var result = await vaultService.PlanIngestionAsync(
            resolved.Actor,
            new VaultIngestInput(req.FileAssetId, req.DocumentTitle, req.DocType, req.MimeType, req.ClientOrganisationId),
            cancellationToken);
        if (!result.Succeeded || result.Plan is null)
        {
            return AdvisoryOutcomeToResult(false, result.Failure, result, http.TraceIdentifier);
        }

        var doc = new CompanyAiKnowledgeDoc
        {
            Id = "cdoc_" + Guid.NewGuid().ToString("N"),
            VaultId = vault.Id,
            OrgId = result.Plan.OrgId,
            DocumentTitle = result.Plan.DocumentTitle,
            DocType = result.Plan.DocType,
            MimeType = result.Plan.MimeType,
            Status = VaultDocumentStates.Indexed,
            ChunkCount = Math.Max(1, result.Plan.ChunkCount),
            UploadedByUserId = resolved.Actor.UserId,
            FileAssetId = string.IsNullOrWhiteSpace(result.Plan.FileAssetId) ? null : result.Plan.FileAssetId,
            CreatedAt = now
        };
        db.Set<CompanyAiKnowledgeDoc>().Add(doc);
        await db.SaveChangesAsync(cancellationToken);

        return JsonResult(StatusCodes.Status201Created, new { plan = result.Plan with { Persisted = true, VaultId = vault.Id }, document = doc });
    }

    private static async Task<IResult> VaultQuery(
        HttpContext http,
        CompanyVaultService vaultService,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var (ok, req) = await ReadJsonAsync<CompanyVaultQueryRequest>(http.Request, cancellationToken);
        if (!ok || req is null) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var result = await vaultService.QueryAsync(
            resolved.Actor,
            new VaultQueryInput(req.Question, req.PermittedSourceIds, req.MaxCitations, req.ClientOrganisationId),
            cancellationToken);
        return AdvisoryOutcomeToResult(result.Succeeded, result.Failure, result, http.TraceIdentifier);
    }

    private static async Task<IResult> VaultGenerateBoq(
        string projectId,
        HttpContext http,
        CompanyVaultService vaultService,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var (ok, req) = await ReadJsonAsync<CompanyBoqEstimateRequest>(http.Request, cancellationToken);
        if (!ok || req is null) return ProblemResult("invalid-metadata", http.TraceIdentifier);

        var result = await vaultService.DraftBoqAsync(
            resolved.Actor,
            new BoqDraftInput(
                projectId,
                req.Assumptions,
                req.Quantity,
                req.RateMinorUnits,
                req.ClientOrganisationId,
                req.InvitationId,
                req.DrawingUrl),
            cancellationToken);
        return AdvisoryOutcomeToResult(result.Succeeded, result.Failure, result, http.TraceIdentifier);
    }

    private static async Task<(bool Authorized, Quotation? Quote, string? RecipientUserId)> ResolveClarificationAccessAsync(
        ActorContext actor,
        string quotationId,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var quote = await db.Set<Quotation>().AsNoTracking()
            .SingleOrDefaultAsync(q => q.Id == quotationId, cancellationToken);
        if (quote is null) return (false, null, null);

        var project = await db.Projects.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == quote.ProjectId, cancellationToken);
        if (project is null || string.IsNullOrWhiteSpace(project.OwnerUserId))
        {
            return (false, null, null);
        }

        if (actor.Role == ActorRole.Owner && string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal))
        {
            if (!string.Equals(quote.Status, QuotationStatuses.Submitted, StringComparison.Ordinal)
                || quote.SubmittedAt is null)
            {
                return (false, null, null);
            }

            var org = await db.Organisations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == quote.OrgId, cancellationToken);
            return (org is not null, quote, org?.OwnerPmUserId);
        }

        if (actor.Role == ActorRole.ContractorPm)
        {
            var memberships = await db.Set<OrganisationMembership>().AsNoTracking()
                .Where(m => m.UserId == actor.UserId)
                .ToListAsync(cancellationToken);
            if (PrivateInvitationRules.ActivePmOrgIds(actor.UserId, memberships).Contains(quote.OrgId, StringComparer.Ordinal))
            {
                return (true, quote, project.OwnerUserId);
            }
        }

        return (false, null, null);
    }

    private static IResult AdvisoryOutcomeToResult(bool succeeded, string? failure, object body, string traceId)
    {
        if (succeeded)
        {
            return JsonResult(StatusCodes.Status200OK, body);
        }

        var status = failure switch
        {
            "unauthenticated" => StatusCodes.Status401Unauthorized,
            "wrong-role" => StatusCodes.Status403Forbidden,
            "not-owner" or "not-available" => StatusCodes.Status404NotFound,
            "quota-exceeded" => StatusCodes.Status429TooManyRequests,
            "provider-failed" or "provider-timeout" => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status400BadRequest
        };
        var problem = new ApiProblem
        {
            Title = "Advisory request rejected",
            Status = status,
            Code = failure ?? "unavailable",
            TraceId = string.IsNullOrWhiteSpace(traceId) ? "unassigned" : traceId
        };
        return JsonResult(status, problem, null, ApiProblem.MediaType);
    }

    private static async Task<IResult> MarkProjectTenderReady(
        string projectId,
        HttpContext http,
        OwnerDraftApplicationService drafts,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var read = await drafts.ReadAsync(resolved.Actor, projectId, cancellationToken);
        if (!read.Succeeded || read.Project is null || resolved.Actor is null)
        {
            return ProblemResult(read.Failure, http.TraceIdentifier);
        }

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(read.Project.Title)) missing.Add("title");
        if (string.IsNullOrWhiteSpace(read.Project.District)) missing.Add("district");
        if (string.IsNullOrWhiteSpace(read.Project.Location)) missing.Add("location");
        if (string.IsNullOrWhiteSpace(read.Project.ProjectType)) missing.Add("projectType");
        if (missing.Count > 0)
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, $"Required fields missing: {string.Join(", ", missing)}.");
        }

        var now = DateTimeOffset.UtcNow;
        db.Set<ProjectStatusHistory>().Add(new ProjectStatusHistory
        {
            Id = "psh_" + Guid.NewGuid().ToString("N"),
            ProjectId = read.Project.Id,
            PreviousStatus = read.Project.Status,
            NewStatus = read.Project.Status,
            ChangedByUserId = resolved.Actor.UserId,
            ReasonOrNotes = "Owner validated project readiness for private tendering.",
            CreatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new
        {
            projectId = read.Project.Id,
            status = read.Project.Status,
            readinessPct = 100,
            missingFields = Array.Empty<string>(),
            ready = true
        });
    }

    private static async Task<IResult> GetProjectStatusHistory(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);

        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (project is null) return ProblemResult("not-found", http.TraceIdentifier);

        var authorized = resolved.Actor.Role == ActorRole.PlatformAdmin
            || (resolved.Actor.Role == ActorRole.Owner && string.Equals(project.OwnerUserId, resolved.Actor.UserId, StringComparison.Ordinal));
        if (!authorized && resolved.Actor.Role == ActorRole.ContractorPm)
        {
            var memberships = await db.Set<OrganisationMembership>().AsNoTracking()
                .Where(m => m.UserId == resolved.Actor.UserId)
                .ToListAsync(cancellationToken);
            var orgIds = PrivateInvitationRules.ActivePmOrgIds(resolved.Actor.UserId, memberships);
            authorized = await db.Set<TenderInvitation>().AsNoTracking()
                .AnyAsync(i => i.ProjectId == projectId && orgIds.Contains(i.OrgId), cancellationToken);
        }

        if (!authorized) return ProblemResult("not-found", http.TraceIdentifier);

        var items = await db.Set<ProjectStatusHistory>()
            .AsNoTracking()
            .Where(h => h.ProjectId == projectId)
            .OrderBy(h => h.CreatedAt)
            .ToArrayAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new { items });
    }

    private static async Task<IResult> ListAllOwnerTenders(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var rounds = await db.Set<TenderRound>().AsNoTracking()
            .Where(r => r.OwnerUserId == resolved.Actor.UserId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
        var roundIds = rounds.Select(r => r.Id).ToArray();
        var invitations = await db.Set<TenderInvitation>().AsNoTracking()
            .Where(i => roundIds.Contains(i.TenderRoundId))
            .ToListAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new
        {
            items = rounds.Select(r => M2ResponseMaps.Round(r, invitations.Where(i => i.TenderRoundId == r.Id).ToArray())).ToArray()
        });
    }

    private static async Task<IResult> CancelOwnerProjectTenderRound(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var round = await db.Set<TenderRound>().AsNoTracking()
            .Where(r => r.ProjectId == projectId && r.OwnerUserId == resolved.Actor.UserId && r.Status == "Open")
        var round = await db.Set<TenderRound>().AsNoTracking()
            .Where(r => r.ProjectId == projectId && r.Status == "Open")
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return round is null
            ? ProblemResult("not-found", http.TraceIdentifier)
            : await CancelOwnerTenderRound(round.Id, http, db, cancellationToken);
    }

    private static Task<IResult> CancelSingleInvitationByProject(
        string projectId,
        string tenderId,
        string invitationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken) =>
        CancelSingleInvitation(tenderId, invitationId, http, db, cancellationToken);

    private static async Task<IResult> ListTenderAddenda(
        string tenderId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);

        var round = await db.Set<TenderRound>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == tenderId, cancellationToken);
        if (round is null)
        {
            var inv = await db.Set<TenderInvitation>().AsNoTracking().SingleOrDefaultAsync(i => i.Id == tenderId, cancellationToken);
            if (inv is not null)
            {
                round = await db.Set<TenderRound>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == inv.TenderRoundId, cancellationToken);
            }
        }
        if (round is null) return ProblemResult("not-found", http.TraceIdentifier);

        var authorized = resolved.Actor.Role == ActorRole.Owner && string.Equals(round.OwnerUserId, resolved.Actor.UserId, StringComparison.Ordinal);
        if (!authorized && resolved.Actor.Role == ActorRole.ContractorPm)
        {
            var memberships = await db.Set<OrganisationMembership>().AsNoTracking()
                .Where(m => m.UserId == resolved.Actor.UserId)
                .ToListAsync(cancellationToken);
            var orgIds = PrivateInvitationRules.ActivePmOrgIds(resolved.Actor.UserId, memberships);
            authorized = await db.Set<TenderInvitation>().AsNoTracking()
                .AnyAsync(i => i.TenderRoundId == round.Id && orgIds.Contains(i.OrgId), cancellationToken);
        }
        if (!authorized) return ProblemResult("not-found", http.TraceIdentifier);

        var items = await db.Set<TenderAddendumNote>()
            .AsNoTracking()
            .Where(a => a.TenderRoundId == round.Id)
            .OrderBy(a => a.VersionNo)
            .ThenBy(a => a.CreatedAt)
            .ToArrayAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new { items });
    }

    private static async Task<IResult> ListOwnerProjectQuotes(
        string projectId,
        HttpContext http,
        OwnerQuoteComparisonService service,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var project = await db.Projects.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId && p.OwnerUserId == resolved.Actor.UserId, cancellationToken);
        if (project is null)
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var latestRoundId = await db.Set<TenderRound>().AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(latestRoundId))
        {
            return JsonResult(StatusCodes.Status200OK, new { items = Array.Empty<object>() });
        }

        return await ListOwnerSubmittedQuotes(projectId, latestRoundId, http, service, cancellationToken);
    }

    private static async Task<IResult> RejectSubmittedQuote(
        string quotationId,
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return ProblemResult("unauthenticated", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return ProblemResult("wrong-role", http.TraceIdentifier);

        var quote = await db.Set<Quotation>().SingleOrDefaultAsync(q => q.Id == quotationId, cancellationToken);
        if (quote is null
            || !string.Equals(quote.Status, QuotationStatuses.Submitted, StringComparison.Ordinal)
            || quote.SubmittedAt is null)
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }
        if (quote is null) return ProblemResult("not-found", http.TraceIdentifier);

        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == quote.ProjectId, cancellationToken);
        if (project is null || !string.Equals(project.OwnerUserId, resolved.Actor.UserId, StringComparison.Ordinal))
        {
            return ProblemResult("not-found", http.TraceIdentifier);
        }

        var (ok, req) = await ReadJsonAsync<OwnerQuotationRejectRequest>(http.Request, cancellationToken);
        if (!ok || string.IsNullOrWhiteSpace(req?.Reason))
        {
            return ProblemResult("invalid-metadata", http.TraceIdentifier, "Rejection reason is required.");
        }

        // Preserve immutable submitted quotation; append owner feedback as pre-award clarification & audit event
        var now = DateTimeOffset.UtcNow;
        var note = new QuotationClarification
        {
            Id = "clr_" + Guid.NewGuid().ToString("N"),
            QuotationId = quote.Id,
            SenderUserId = resolved.Actor.UserId,
            RecipientUserId = quote.SubmittedByUserId ?? resolved.Actor.UserId,
            MessageText = $"[Quotation Declined by Owner] {req.Reason.Trim()}",
            SentAt = now
        };
        db.Set<QuotationClarification>().Add(note);
        db.Set<AuditLogEvent>().Add(new AuditLogEvent
        {
            Id = "aud_" + Guid.NewGuid().ToString("N"),
            EntityType = "Quotation",
            EntityId = quote.Id,
            ActionType = "QuotationDeclinedByOwner",
            ActorUserId = resolved.Actor.UserId,
            ActorRole = "Owner",
            ProjectId = quote.ProjectId,
            ActorOrgId = quote.OrgId,
            Summary = "Owner declined submitted quotation with feedback.",
            Rationale = req.Reason.Trim(),
            OccurredAt = now,
            RequestId = http.TraceIdentifier
        });
        await db.SaveChangesAsync(cancellationToken);

        return JsonResult(StatusCodes.Status200OK, new { status = "Declined", quotationId = quote.Id, recordedAt = now });
    }

    private static Task<IResult> ListClarificationsByQuery(
        HttpContext http,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        var quotationId = http.Request.Query["quotationId"].FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(quotationId)
            ? Task.FromResult(ProblemResult("invalid-metadata", http.TraceIdentifier, "quotationId query parameter is required."))
            : ListClarifications(quotationId, http, db, cancellationToken);
    }

    private static IResult ProblemResult(string? failure, string traceId, string? detail = null)
    {
        var problem = M2ProblemMapper.FromFailure(failure, traceId, detail);
        return JsonResult(problem.Status, problem, null, ApiProblem.MediaType);
    }

    private static IResult JsonResult(int statusCode, object body, string? etag = null, string contentType = "application/json") =>
        new M2CoreEtagResult(statusCode, body, etag, contentType);

    private static async Task<(bool Succeeded, T? Value)> ReadJsonAsync<T>(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            if (request.ContentLength is 0)
            {
                return (true, default);
            }

            using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var raw = await reader.ReadToEndAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return (true, default);
            }

            var value = JsonSerializer.Deserialize<T>(raw, Json);
            return (true, value);
        }
        catch (JsonException)
        {
            return (false, default);
        }
    }

    private sealed class M2CoreEtagResult(int statusCode, object body, string? etag, string contentType) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            if (!string.IsNullOrWhiteSpace(etag))
            {
                httpContext.Response.Headers.ETag = etag;
            }

            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.ContentType = contentType;
            await JsonSerializer.SerializeAsync(httpContext.Response.Body, body, body.GetType(), Json, httpContext.RequestAborted);
        }
    }
}
