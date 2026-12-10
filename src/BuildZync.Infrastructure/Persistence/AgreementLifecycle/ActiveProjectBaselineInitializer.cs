using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence.AgreementLifecycle;

/// <summary>
/// Idempotently initializes active project schedule bounds, WBS WorkPackage, BOQ-aligned milestones,
/// and the initial Owner-PM chat thread. Invoked synchronously inside <see cref="EfAgreementLifecycleService.ConfirmAgreementAsync"/>
/// for immediate availability and idempotently by <see cref="EfActiveProjectActivationConsumer"/>.
/// </summary>
internal static class ActiveProjectBaselineInitializer
{
    private static readonly (int Order, string Title, decimal WeightPct, double OffsetFraction)[] FallbackStages =
    [
        (1, "Mobilisation & Substructure", 25.00m, 0.25),
        (2, "Superstructure Frame", 35.00m, 0.60),
        (3, "Masonry & MEP Rough-In", 25.00m, 0.85),
        (4, "Finishes & Handover", 15.00m, 1.00)
    ];

    public static async Task EnsureInitializedAsync(
        BuildZyncDbContext db,
        Project project,
        Agreement? agreement,
        Quotation? quotation,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(project);

        var startDate = project.StartDate
            ?? agreement?.AgreedStartDate
            ?? quotation?.ProposedStartDate
            ?? DateOnly.FromDateTime(now.UtcDateTime);

        var durationMonths = Math.Max(1, quotation?.ProposedDurationMonths ?? project.RequestedHandoverMonths);
        var targetDate = project.ExpectedCompletionDate
            ?? quotation?.EstimatedCompletionDate
            ?? startDate.AddMonths(durationMonths);

        if (targetDate <= startDate)
        {
            targetDate = startDate.AddDays(Math.Max(28, durationMonths * 30));
        }

        if (project.StartDate != startDate || project.ExpectedCompletionDate != targetDate)
        {
            project.StartDate = startDate;
            project.ExpectedCompletionDate = targetDate;
        }

        var existingWorkPackage = db.Set<WorkPackage>().Local
            .FirstOrDefault(w => w.ProjectId == project.Id)
            ?? await db.Set<WorkPackage>()
                .Where(w => w.ProjectId == project.Id)
                .OrderBy(w => w.DisplayOrder)
                .FirstOrDefaultAsync(cancellationToken);

        string wpId;
        if (existingWorkPackage is null)
        {
            wpId = "wp_" + Guid.NewGuid().ToString("N")[..24];
            db.Set<WorkPackage>().Add(new WorkPackage
            {
                Id = wpId,
                ProjectId = project.Id,
                Code = "WP-01",
                Title = "Project Mobilization & Execution Baseline",
                Description = $"Baseline execution work package initialized from agreement {agreement?.ContractRefNo ?? project.ProjectCode}.",
                DisplayOrder = 1,
                CreatedAt = now
            });
        }
        else
        {
            wpId = existingWorkPackage.Id;
        }

        var hasMilestone = db.Set<Milestone>().Local.Any(m => m.ProjectId == project.Id)
            || await db.Set<Milestone>().AsNoTracking().AnyAsync(m => m.ProjectId == project.Id, cancellationToken);
        if (!hasMilestone)
        {
            var plannedAmount = agreement?.AgreedContractSumMinorUnits > 0
                ? agreement.AgreedContractSumMinorUnits
                : (quotation?.TotalBidMinorUnits > 0
                    ? quotation.TotalBidMinorUnits
                    : project.ApprovedContractMinorUnits);

            var quoteId = agreement?.QuotationId ?? quotation?.Id;
            var boqItems = string.IsNullOrWhiteSpace(quoteId)
                ? []
                : await db.Set<QuotationLineItem>().AsNoTracking()
                    .Where(q => q.QuotationId == quoteId && !q.IsOptional && q.AmountMinorUnits > 0)
                    .OrderBy(q => q.SortOrder)
                    .ThenBy(q => q.Id)
                    .ToListAsync(cancellationToken);

            SeedMilestonesFromBoqOrFallback(db, project.Id, wpId, boqItems, plannedAmount, startDate, targetDate, now);
        }

        var hasOwnerPmThread = db.Set<ProjectChatThread>().Local.Any(t => t.ProjectId == project.Id && t.ThreadKind == "OwnerAndPm")
            || await db.Set<ProjectChatThread>().AsNoTracking()
                .AnyAsync(t => t.ProjectId == project.Id && t.ThreadKind == "OwnerAndPm", cancellationToken);
        if (!hasOwnerPmThread)
        {
            var creatorUserId = project.OwnerUserId ?? agreement?.OwnerUserId;
            if (!string.IsNullOrWhiteSpace(creatorUserId))
            {
                db.Set<ProjectChatThread>().Add(new ProjectChatThread
                {
                    Id = "thr_" + Guid.NewGuid().ToString("N")[..24],
                    ProjectId = project.Id,
                    ThreadKind = "OwnerAndPm",
                    Visibility = "OwnerAndContractor",
                    CreatedByUserId = creatorUserId,
                    CreatedAt = now
                });
            }
        }
    }

    private static void SeedMilestonesFromBoqOrFallback(
        BuildZyncDbContext db,
        string projectId,
        string workPackageId,
        List<QuotationLineItem> boqItems,
        long plannedAmount,
        DateOnly startDate,
        DateOnly targetDate,
        DateTimeOffset now)
    {
        var totalDays = Math.Max(28, targetDate.DayNumber - startDate.DayNumber);
        var stageTemplates = BuildStageTemplates(boqItems);

        long allocatedAmount = 0L;
        decimal allocatedWeight = 0.00m;
        double cumulativeWeightFraction = 0.0;

        for (var i = 0; i < stageTemplates.Count; i++)
        {
            var isLast = i == stageTemplates.Count - 1;
            var spec = stageTemplates[i];

            var weight = isLast
                ? Math.Max(0.01m, Math.Round(100.00m - allocatedWeight, 2, MidpointRounding.AwayFromZero))
                : spec.WeightPct;
            allocatedWeight += weight;

            var stageAmount = isLast
                ? Math.Max(0L, plannedAmount - allocatedAmount)
                : (long)Math.Round(plannedAmount * (weight / 100.0m), MidpointRounding.AwayFromZero);
            allocatedAmount += stageAmount;

            cumulativeWeightFraction = isLast ? 1.0 : Math.Min(1.0, cumulativeWeightFraction + (double)(weight / 100.0m));
            var dayOffset = isLast
                ? totalDays
                : Math.Max(7, (int)Math.Round(totalDays * cumulativeWeightFraction));
            var milestoneDate = startDate.AddDays(Math.Min(totalDays, dayOffset));

            db.Set<Milestone>().Add(new Milestone
            {
                Id = "ms_" + Guid.NewGuid().ToString("N")[..24],
                ProjectId = projectId,
                WorkPackageId = workPackageId,
                Title = spec.Title,
                SequenceOrder = i + 1,
                WeightPercentage = weight,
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

    private static List<(string Title, decimal WeightPct)> BuildStageTemplates(List<QuotationLineItem> boqItems)
    {
        if (boqItems.Count == 0)
        {
            return FallbackStages.Select(s => (s.Title, s.WeightPct)).ToList();
        }

        var groups = new List<List<QuotationLineItem>>();
        const int maxMilestones = 6;
        if (boqItems.Count <= maxMilestones)
        {
            foreach (var item in boqItems)
            {
                groups.Add([item]);
            }
        }
        else
        {
            const int bucketCount = 5;
            var chunkSize = (int)Math.Ceiling(boqItems.Count / (double)bucketCount);
            for (var idx = 0; idx < boqItems.Count; idx += chunkSize)
            {
                groups.Add(boqItems.GetRange(idx, Math.Min(chunkSize, boqItems.Count - idx)));
            }
        }

        var totalBoqAmount = boqItems.Sum(i => Math.Max(0L, i.AmountMinorUnits ?? 0L));
        if (totalBoqAmount <= 0L)
        {
            return FallbackStages.Select(s => (s.Title, s.WeightPct)).ToList();
        }

        var result = new List<(string Title, decimal WeightPct)>(groups.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            var groupSum = group.Sum(x => Math.Max(0L, x.AmountMinorUnits ?? 0L));
            var weight = Math.Max(0.01m, Math.Round((groupSum * 100.0m) / totalBoqAmount, 2, MidpointRounding.AwayFromZero));

            var rawTitle = group.Count == 1
                ? group[0].Description.Trim()
                : $"Phase {i + 1}: {group[0].Description.Trim()} (+{group.Count - 1} items)";
            var title = rawTitle.Length > 180 ? rawTitle[..180] : rawTitle;
            result.Add((string.IsNullOrWhiteSpace(title) ? $"Milestone Stage {i + 1}" : title, weight));
        }

        return result;
    }
}
