using BuildZync.Application.Features.DecisionsVariations;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Application.Tests;

/// <summary>M6-12 — variation summary projection including AppliedToBaseline mapping.</summary>
public class VariationProjectionPolicyTests
{
    private readonly VariationProjectionPolicy _policy = new();

    [Fact]
    public void Maps_Approved_And_Applied_Statuses()
    {
        var approved = Sample(VariationStatus.Approved, applied: false);
        Assert.Equal("Approved", _policy.Project(approved).Status);

        var applied = Sample(VariationStatus.Approved, applied: true);
        var dto = _policy.Project(applied);
        Assert.Equal("AppliedToBaseline", dto.Status);
        Assert.Equal("150000000", dto.AssessedCostImpact!.AmountMinorUnits);
        Assert.Equal(7, dto.AssessedDayImpact);
    }

    private static VariationRequest Sample(VariationStatus status, bool applied) =>
        new(
            Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"),
            Guid.Parse("11111111-1111-4111-8111-111111111111"),
            "VAR-2026-004",
            "Rooftop Pergola",
            "Add timber pergola",
            1_500_000_00,
            7,
            VariationInitiatorRole.ContractorPm,
            Guid.Parse("44444444-4444-4444-8444-444444444444"),
            status,
            VariationPartyDecision.Approved,
            VariationPartyDecision.Approved,
            applied,
            DateTimeOffset.Parse("2026-11-19T13:00:00Z"),
            Guid.Parse("33333333-3333-4333-8333-333333333333"),
            null,
            ProposalVersion: 1,
            RowVersion: 3,
            DateTimeOffset.Parse("2026-11-19T12:00:00Z"),
            Lines: []);
}
