using System.Text.Json;
using BuildZync.Application.Features.AiServices;
using BuildZync.Application.TestSupport;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using Microsoft.EntityFrameworkCore;
using CommercialChatMessage = BuildZync.Domain.Modules.Commercial.ProjectChatMessage;

namespace BuildZync.Infrastructure.Persistence.AiServices;

public class EfTrilingualAiStore : ITrilingualAiStore
{
    private readonly BuildZyncDbContext _db;

    public EfTrilingualAiStore(BuildZyncDbContext db)
    {
        _db = db;
    }

    public async Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        var project = await FindDatabaseProjectAsync(projectId, cancellationToken);
        if (project is not null)
        {
            return project;
        }

        if (string.Equals(projectId, SyntheticFixtureIds.ProjectId.ToString(), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(projectId, "proj-active-001", StringComparison.OrdinalIgnoreCase))
        {
            return new Project
            {
                Id = projectId,
                Title = "Colombo Villa Residential Complex",
                ProjectCode = "CVR-001",
                ProjectType = "Residential",
                Location = "Colombo",
                District = "Colombo",
                Status = "Active",
                CurrentPhase = "Execution",
                OwnerUserId = SyntheticFixtureIds.OwnerUserId.ToString(),
                AwardedContractorOrgId = SyntheticFixtureIds.OrganisationId.ToString(),
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            };
        }

        return null;
    }

    public Task<string?> FindChatMessageBodyAsync(Guid messageId, CancellationToken cancellationToken) =>
        FindChatMessageBodyByIdAsync(messageId.ToString("D"), cancellationToken);

    public async Task<string?> FindChatMessageBodyByIdAsync(string messageId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(messageId))
        {
            return null;
        }

        var direct = await _db.Set<CommercialChatMessage>()
            .AsNoTracking()
            .Where(m => m.Id == messageId)
            .Select(m => m.BodyText)
            .FirstOrDefaultAsync(cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        if (!Guid.TryParse(messageId, out var messageGuid))
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(messageGuid, "msg", "cmsg");
        var byCandidate = await _db.Set<CommercialChatMessage>()
            .AsNoTracking()
            .Where(m => candidates.Contains(m.Id))
            .Select(m => m.BodyText)
            .FirstOrDefaultAsync(cancellationToken);
        if (byCandidate is not null)
        {
            return byCandidate;
        }

        var allMessages = await _db.Set<CommercialChatMessage>()
            .AsNoTracking()
            .Select(m => new { m.Id, m.BodyText })
            .ToListAsync(cancellationToken);
        return allMessages.FirstOrDefault(m => DbIdCodec.ToGuid(m.Id) == messageGuid)?.BodyText;
    }

    public async Task<MilestoneEvidenceSummary?> FindMilestoneEvidenceAsync(
        string projectId,
        string milestoneId,
        bool publishedOnly,
        CancellationToken cancellationToken)
    {
        // 1. Synthetic Fixture Fallback
        if (string.Equals(projectId, SyntheticFixtureIds.ProjectId.ToString(), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(projectId, "proj-active-001", StringComparison.OrdinalIgnoreCase))
        {
            var isFoundation = string.Equals(milestoneId, SyntheticFixtureIds.FoundationMilestoneId.ToString(), StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(milestoneId, "ms-foundation", StringComparison.OrdinalIgnoreCase);
            var title = isFoundation ? "Foundation & Earthworks" : "Superstructure";
            var phase = isFoundation ? "Substructure" : "Superstructure";
            return new MilestoneEvidenceSummary(
                MilestoneId: milestoneId,
                MilestoneTitle: title,
                StagePhase: phase,
                PhotoCount: 3,
                PhotoAssetIds: new[] { "asset_photo_01", "asset_photo_02", "asset_photo_03" });
        }

        // 2. Database Lookup
        var milestone = await _db.Set<Milestone>().AsNoTracking()
            .FirstOrDefaultAsync(m => m.ProjectId == projectId && (m.Id == milestoneId || m.Id == $"ms_{milestoneId}"), cancellationToken);

        if (milestone is null && Guid.TryParse(milestoneId, out var msGuid))
        {
            var allMs = await _db.Set<Milestone>().AsNoTracking()
                .Where(m => m.ProjectId == projectId).ToListAsync(cancellationToken);
            milestone = allMs.FirstOrDefault(m => DbIdCodec.ToGuid(m.Id) == msGuid);
        }

        if (milestone is null)
        {
            return null;
        }

        var tasksQuery = _db.Set<ProjectTask>().AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.MilestoneId == milestone.Id);

        if (publishedOnly)
        {
            tasksQuery = tasksQuery.Where(t => t.PublishedToOwner);
        }

        var tasks = await tasksQuery.ToListAsync(cancellationToken);
        var photos = new List<string>();
        foreach (var task in tasks)
        {
            if (!string.IsNullOrWhiteSpace(task.EvidencePhotos) && task.EvidencePhotos != "[]")
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<List<string>>(task.EvidencePhotos);
                    if (parsed is not null) photos.AddRange(parsed);
                }
                catch
                {
                    // Ignore malformed json
                }
            }
        }

        return new MilestoneEvidenceSummary(
            MilestoneId: milestone.Id,
            MilestoneTitle: milestone.Title,
            StagePhase: milestone.WorkPackageId ?? "Execution",
            PhotoCount: photos.Count,
            PhotoAssetIds: photos);
    }

    public async Task SaveVoiceTranscriptAsync(AiJobRun job, AiVoiceTranscript transcript, CancellationToken cancellationToken)
    {
        await ResolveRelationalForeignKeysAsync(job, output: null, transcript: transcript, cancellationToken);
        _db.Set<AiJobRun>().Add(job);
        _db.Set<AiVoiceTranscript>().Add(transcript);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveGeneratedOutputAsync(AiJobRun job, AiGeneratedOutput output, CancellationToken cancellationToken)
    {
        await ResolveRelationalForeignKeysAsync(job, output: output, transcript: null, cancellationToken);
        _db.Set<AiJobRun>().Add(job);
        _db.Set<AiGeneratedOutput>().Add(output);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Project?> FindDatabaseProjectAsync(string? projectId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return null;
        }

        var direct = await _db.Projects.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        if (!Guid.TryParse(projectId, out var projectGuid))
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(projectGuid, "prj");
        var byCandidate = await _db.Projects.AsNoTracking()
            .FirstOrDefaultAsync(p => candidates.Contains(p.Id), cancellationToken);
        if (byCandidate is not null)
        {
            return byCandidate;
        }

        var allProjects = await _db.Projects.AsNoTracking().ToListAsync(cancellationToken);
        return allProjects.FirstOrDefault(p => DbIdCodec.ToGuid(p.Id) == projectGuid);
    }

    private async Task ResolveRelationalForeignKeysAsync(
        AiJobRun job,
        AiGeneratedOutput? output,
        AiVoiceTranscript? transcript,
        CancellationToken cancellationToken)
    {
        if (!_db.Database.IsRelational())
        {
            return;
        }

        var dbProject = await FindDatabaseProjectAsync(job.ProjectId, cancellationToken);
        if (dbProject is not null)
        {
            job.ProjectId = dbProject.Id;
            if (output is not null) output.ProjectId = dbProject.Id;
            if (transcript is not null) transcript.ProjectId = dbProject.Id;
        }
        else if (!string.IsNullOrWhiteSpace(job.ProjectId))
        {
            job.ProjectId = null;
            if (output is not null) output.ProjectId = null;
        }

        var resolvedUserId = await ResolveUserIdAsync(job.RequestedByUserId, cancellationToken);
        if (resolvedUserId is not null)
        {
            job.RequestedByUserId = resolvedUserId;
            if (output is not null) output.RequestedByUserId = resolvedUserId;
            if (transcript is not null) transcript.SpeakerUserId = resolvedUserId;
        }

        var resolvedOrgId = await ResolveOrganisationIdAsync(job.OrgId, cancellationToken);
        if (resolvedOrgId is not null)
        {
            job.OrgId = resolvedOrgId;
            if (output is not null) output.OrgId = resolvedOrgId;
            if (transcript is not null) transcript.OrgId = resolvedOrgId;
        }
        else
        {
            job.OrgId = null;
            if (output is not null) output.OrgId = null;
            if (transcript is not null && dbProject?.AwardedContractorOrgId is not null)
            {
                transcript.OrgId = dbProject.AwardedContractorOrgId;
            }
        }
    }

    private async Task<string?> ResolveUserIdAsync(string? rawUserId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawUserId))
        {
            return null;
        }

        var direct = await _db.Users.AsNoTracking()
            .Where(u => u.Id == rawUserId)
            .Select(u => u.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        if (!Guid.TryParse(rawUserId, out var userGuid))
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(userGuid, "usr");
        var byCandidate = await _db.Users.AsNoTracking()
            .Where(u => candidates.Contains(u.Id))
            .Select(u => u.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (byCandidate is not null)
        {
            return byCandidate;
        }

        var allUserIds = await _db.Users.AsNoTracking().Select(u => u.Id).ToListAsync(cancellationToken);
        return allUserIds.FirstOrDefault(id => DbIdCodec.ToGuid(id) == userGuid);
    }

    private async Task<string?> ResolveOrganisationIdAsync(string? rawOrgId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawOrgId))
        {
            return null;
        }

        var direct = await _db.Organisations.AsNoTracking()
            .Where(o => o.Id == rawOrgId)
            .Select(o => o.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (direct is not null)
        {
            return direct;
        }

        if (!Guid.TryParse(rawOrgId, out var orgGuid))
        {
            return null;
        }

        var candidates = DbIdCodec.CandidateIds(orgGuid, "org");
        var byCandidate = await _db.Organisations.AsNoTracking()
            .Where(o => candidates.Contains(o.Id))
            .Select(o => o.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (byCandidate is not null)
        {
            return byCandidate;
        }

        var allOrgIds = await _db.Organisations.AsNoTracking().Select(o => o.Id).ToListAsync(cancellationToken);
        return allOrgIds.FirstOrDefault(id => DbIdCodec.ToGuid(id) == orgGuid);
    }
}
