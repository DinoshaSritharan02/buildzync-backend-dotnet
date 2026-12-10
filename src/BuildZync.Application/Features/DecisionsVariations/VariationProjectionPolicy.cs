using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Application.Features.DecisionsVariations;

/// <summary>M6-12 variation summary projection — baseline-applied flag via Applied status mapping.</summary>
public sealed class VariationProjectionPolicy
{
    public VariationSummaryDto Project(VariationRequest variation) =>
        new(
            variation.Id,
            variation.ProjectId,
            variation.Title,
            MapStatus(variation),
            variation.ProposalVersion,
            MoneyAmountDto.Lkr(variation.CostImpactMinorUnits),
            variation.TimeImpactDays);

    private static string MapStatus(VariationRequest variation) =>
        variation.AppliedToContract
            ? "AppliedToBaseline"
            : variation.Status.ToString();
}
