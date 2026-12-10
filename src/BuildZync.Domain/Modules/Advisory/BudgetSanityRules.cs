using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Modules.Advisory;

public static class BudgetSanityRules
{
    public const string SchemaVersion = "buildzync.internal.ai-03.v1";

    public static BudgetSanityOutcome Review(
        InvitationActor actor,
        Project? project,
        BudgetSanityInput input,
        IReadOnlyList<ApprovedPriceReference> references,
        AiQuotaDecision quota)
    {
        if (!AdvisorySafety.AuthorizeOwner(actor, input.ClientOwnerUserId, out var failure, out var message))
        {
            return BudgetSanityOutcome.Fail(failure!, message!);
        }

        if (!string.IsNullOrWhiteSpace(input.ProjectId)
            && (project is null || !string.Equals(project.Id, input.ProjectId, StringComparison.Ordinal)
                || !string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal)))
        {
            return BudgetSanityOutcome.Fail(AdvisoryFailures.NotOwner, "The project is not available.");
        }

        if (!AdvisorySafety.TryLabel(project is null ? input.ProjectType : project.ProjectType, out _)
            || !AdvisorySafety.TryLabel(project is null ? input.District : project.District, out _)
            || !AdvisorySafety.TryOwnerText(input.ScopeNote, out _, out _))
        {
            return BudgetSanityOutcome.Fail(AdvisoryFailures.InvalidInput, "The budget request is not valid.");
        }

        long? target = null;
        string? targetSource = null;
        if (input.TargetBudgetMinorUnitsWire is not null)
        {
            if (!LkrMinorUnits.TryParseNonNegativeWire(input.TargetBudgetMinorUnitsWire, out var parsed, out _))
            {
                return BudgetSanityOutcome.Fail(
                    AdvisoryFailures.InvalidMoney,
                    "The budget amount is not a valid non-negative LKR minor-unit value.");
            }

            target = parsed.Value;
            targetSource = "request.target-budget-minor-units";
        }
        else if (project?.BaselineBudgetMinorUnits is long stored)
        {
            target = stored;
            targetSource = "projects.baseline_budget_minor_units";
        }

        var disposition = AdvisoryDisposition.Ephemeral(SchemaVersion, quota);
        var limitations = new List<string>
        {
            "This review is advisory and is not a contractual quote.",
            "OP-01 financial governance remains open. This advisory does not change the stored budget.",
            "No tax, rounding, or contingency policy was applied."
        };
        if (quota.State == AdvisoryLabels.QuotaUnset)
        {
            limitations.Add("Usage quota policy is unset. The physical requests_per_hour default was not applied.");
        }

        var usable = references.Where(reference =>
                !string.IsNullOrWhiteSpace(reference.SourceId) && reference.LowMinorUnits <= reference.HighMinorUnits)
            .ToArray();
        if (usable.Length == 0 || target is null)
        {
            limitations.Add("Approved reference pricing is not available for a comparison. No construction rate was calculated.");
            return BudgetSanityOutcome.Ready(
                disposition,
                false,
                target,
                targetSource,
                [],
                [],
                ["No approved reference price was supplied."],
                limitations);
        }

        var reviewAreas = new List<string>();
        var sources = new List<SourceDisclosure>();
        var assumptions = new List<string>();
        foreach (var reference in usable.OrderBy(reference => reference.SourceId, StringComparer.Ordinal))
        {
            var position = target < reference.LowMinorUnits
                ? "below"
                : target > reference.HighMinorUnits
                    ? "above"
                    : "within";
            reviewAreas.Add("Target is " + position + " the supplied reference interval for " + reference.SourceId + ".");
            sources.Add(new SourceDisclosure(reference.SourceId, "Approved reference interval supplied to this review."));
            assumptions.Add(reference.Limitation);
        }

        return BudgetSanityOutcome.Ready(disposition, true, target, targetSource, reviewAreas, sources, assumptions, limitations);
    }
}
