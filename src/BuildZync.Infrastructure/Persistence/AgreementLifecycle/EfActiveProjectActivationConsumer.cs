using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence.AgreementLifecycle;

/// <summary>
/// Idempotently initializes active execution starter records (WBS WorkPackage + initial Milestone)
/// and sends deep-linked activation notifications to the Project Owner and Contractor PMs
/// when an Agreement transitions a Project to Active.
/// </summary>
public sealed class EfActiveProjectActivationConsumer(BuildZyncDbContext db) : IActiveProjectActivationConsumer
{
    public async Task<ActivationConsumerDecision> HandleProjectActivatedAsync(
        ProjectActivationEventContractV1 activationEvent,
        CancellationToken cancellationToken = default)
    {
        var project = await db.Projects.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == activationEvent.ProjectId, cancellationToken);
        if (project is null)
        {
            return ActivationConsumerDecision.Reject("Activated project record not found.");
        }

        var agreement = await db.Set<Agreement>().AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == activationEvent.AgreementId, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        var hasWorkPackage = await db.Set<WorkPackage>().AsNoTracking()
            .AnyAsync(w => w.ProjectId == project.Id, cancellationToken);
        if (!hasWorkPackage)
        {
            var wpId = "wp_" + Guid.NewGuid().ToString("N")[..24];
            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = wpId,
                ProjectId = project.Id,
                Code = "WP-01",
                Title = "Project Mobilization & Execution Baseline",
                Description = $"Baseline execution work package initialized from agreement {agreement?.ContractRefNo ?? activationEvent.AgreementId}.",
                DisplayOrder = 1,
                CreatedAt = now
            });

            var hasMilestone = await db.Set<Milestone>().AsNoTracking()
                .AnyAsync(m => m.ProjectId == project.Id, cancellationToken);
            if (!hasMilestone)
            {
                var plannedAmount = agreement?.AgreedContractSumMinorUnits > 0
                    ? agreement.AgreedContractSumMinorUnits
                    : project.ApprovedContractMinorUnits;
                var startDate = project.StartDate
                    ?? agreement?.AgreedStartDate
                    ?? DateOnly.FromDateTime(activationEvent.OccurredAt.UtcDateTime);
                var targetDate = project.ExpectedCompletionDate
                    ?? startDate.AddMonths(Math.Max(1, project.RequestedHandoverMonths));
                var totalDays = Math.Max(28, targetDate.DayNumber - startDate.DayNumber);

                var stageSpecs = new (int Order, string Title, decimal WeightPct, double OffsetFraction)[]
                {
                    (1, "Mobilisation & Substructure", 25.00m, 0.25),
                    (2, "Superstructure Frame", 35.00m, 0.60),
                    (3, "Masonry & MEP Rough-In", 25.00m, 0.85),
                    (4, "Finishes & Handover", 15.00m, 1.00)
                };

                long allocated = 0L;
                for (var i = 0; i < stageSpecs.Length; i++)
                {
                    var spec = stageSpecs[i];
                    var stageAmount = i == stageSpecs.Length - 1
                        ? Math.Max(0L, plannedAmount - allocated)
                        : (long)Math.Round(plannedAmount * (spec.WeightPct / 100.0m), MidpointRounding.AwayFromZero);
                    allocated += stageAmount;

                    var milestoneDate = startDate.AddDays(Math.Max(7, (int)Math.Round(totalDays * spec.OffsetFraction)));
                    db.Set<Milestone>().Add(new Milestone
                    {
                        Id = "ms_" + Guid.NewGuid().ToString("N")[..24],
                        ProjectId = project.Id,
                        WorkPackageId = wpId,
                        Title = spec.Title,
                        SequenceOrder = spec.Order,
                        WeightPercentage = spec.WeightPct,
                        TargetDate = milestoneDate,
                        Status = "Planned",
                        PlannedAmountMinorUnits = stageAmount,
                        TotalClaimableAmountMinorUnits = stageAmount,
                        IsLocked = false,
                        CreatedAt = now,
                        RowVersion = 1L
                    });
                }
            }
        }

        await EmitActivationNotificationsAsync(project, agreement, activationEvent, now, cancellationToken);
        return ActivationConsumerDecision.Ok();
    }

    private async Task EmitActivationNotificationsAsync(
        Project project,
        Agreement? agreement,
        ProjectActivationEventContractV1 activationEvent,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var candidateRecipients = new List<(string UserId, string Route, string Title, string Body)>();

        if (!string.IsNullOrWhiteSpace(project.OwnerUserId))
        {
            candidateRecipients.Add((
                project.OwnerUserId,
                $"/workspace/{project.Id}",
                $"Project Activated — {project.Title}",
                $"Mutual agreement {agreement?.ContractRefNo ?? activationEvent.AgreementId} is confirmed. Your active project workspace is ready."));
        }

        if (agreement is not null)
        {
            var contractorRecipients = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(agreement.ContractorConfirmedByUserId))
            {
                contractorRecipients.Add(agreement.ContractorConfirmedByUserId);
            }

            var orgOwnerPm = await db.Organisations.AsNoTracking()
                .Where(o => o.Id == agreement.OrgId)
                .Select(o => o.OwnerPmUserId)
                .FirstOrDefaultAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(orgOwnerPm))
            {
                contractorRecipients.Add(orgOwnerPm);
            }

            foreach (var pmUserId in contractorRecipients)
            {
                candidateRecipients.Add((
                    pmUserId,
                    $"/contractor/projects/{project.Id}",
                    $"Contract Activated — {project.Title}",
                    $"Agreement {agreement.ContractRefNo} has been mutually confirmed. You can now manage tasks, milestones, and claims."));
            }
        }

        if (candidateRecipients.Count == 0)
        {
            return;
        }

        var recipientIds = candidateRecipients.Select(r => r.UserId).Distinct(StringComparer.Ordinal).ToArray();
        var existingUsers = (await db.Users.AsNoTracking()
            .Where(u => recipientIds.Contains(u.Id) && u.AccountState == AccountStates.Active)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        var existingNotifs = (await db.Set<Notification>().AsNoTracking()
            .Where(n => n.SourceEntityType == "ProjectActivation" && n.SourceEntityId == activationEvent.EventId)
            .Select(n => n.RecipientUserId)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var recipient in candidateRecipients)
        {
            if (!existingUsers.Contains(recipient.UserId) || existingNotifs.Contains(recipient.UserId))
            {
                continue;
            }

            db.Set<Notification>().Add(new Notification
            {
                Id = "ntf_" + Guid.NewGuid().ToString("N"),
                RecipientUserId = recipient.UserId,
                Category = "ProjectActivation",
                Title = recipient.Title,
                Body = recipient.Body,
                DeepLinkRoute = recipient.Route,
                IsRead = false,
                ProjectId = project.Id,
                SourceEntityType = "ProjectActivation",
                SourceEntityId = activationEvent.EventId,
                CreatedAt = now
            });
            existingNotifs.Add(recipient.UserId);
        }
    }
}
