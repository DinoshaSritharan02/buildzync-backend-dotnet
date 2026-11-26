using BuildZync.Application.Features.FieldOperations;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.Tests;

public class M5OwnerPublicationBoundaryTests
{
    private static readonly Guid ProjectId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Fact]
    public void Owner_projection_omits_unpublished_evidence_and_private_fields()
    {
        var owner = new ActorContext(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
        var policy = new OwnerPublishedProjectionPolicy();
        var unpublished = Evidence(EvidenceReviewState.Submitted, null);
        var reviewed = Evidence(EvidenceReviewState.Returned, null);
        var published = Evidence(EvidenceReviewState.Published, DateTimeOffset.Parse("2026-11-26T09:00:00Z"));

        Assert.Null(policy.ProjectEvidence(owner, unpublished));
        Assert.Null(policy.ProjectEvidence(owner, reviewed));
        var visible = policy.ProjectEvidence(owner, published);
        Assert.NotNull(visible);
        Assert.Equal(published.EvidenceId, visible!.EvidenceId);
        Assert.Empty(policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedEvidenceDto)));
        Assert.Empty(policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedDailyReportDto)));
    }

    private static OwnerEvidenceSource Evidence(EvidenceReviewState state, DateTimeOffset? publishedAt) =>
        new(
            Guid.Parse("33333333-3333-4333-8333-333333333333"),
            Guid.Parse("44444444-4444-4444-8444-444444444444"),
            ProjectId,
            Guid.Parse("55555555-5555-4555-8555-555555555555"),
            "private/projects/a/evidence.jpg",
            state,
            1,
            publishedAt,
            InternalCaptureCostMinorUnits: 250000);
}
