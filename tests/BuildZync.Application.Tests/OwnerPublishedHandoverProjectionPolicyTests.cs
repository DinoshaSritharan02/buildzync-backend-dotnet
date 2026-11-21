using BuildZync.Application.Features.HandoverReviews;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Application.Tests;

/// <summary>M8-01 — Owner published-only handover projections; private docs stripped.</summary>
public class OwnerPublishedHandoverProjectionPolicyTests
{
    private readonly OwnerPublishedHandoverProjectionPolicy _policy = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Draft_And_Returned_Never_Appear()
    {
        var draft = Sample(HandoverStatus.Draft, submittedAt: null);
        Assert.Null(_policy.Project(ActiveProjectSyntheticFixture.Owner(), draft));

        var returned = Sample(HandoverStatus.ReturnedForRectification, submittedAt: Now);
        Assert.Null(_policy.Project(ActiveProjectSyntheticFixture.Owner(), returned));
    }

    [Fact]
    public void Submitted_Projects_Without_ObjectKeys_Or_FileAsset_Ids()
    {
        var submitted = Sample(HandoverStatus.SubmittedToOwner, submittedAt: Now);
        var dto = _policy.Project(ActiveProjectSyntheticFixture.Owner(), submitted);

        Assert.NotNull(dto);
        Assert.True(dto!.HasCompletionCertificate);
        Assert.True(dto.HasWarrantyPack);
        Assert.Contains("KEYS", dto.CompletedChecklistCodes);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedHandoverDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(HandoverPackageSummaryDto)));
    }

    private static DigitalHandover Sample(HandoverStatus status, DateTimeOffset? submittedAt) =>
        new(
            Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee"),
            SyntheticFixtureIds.ProjectId,
            status,
            PackageVersion: 1,
            SyntheticFixtureIds.ContractorPmUserId,
            CompletionFileAssetId: Guid.NewGuid(),
            WarrantyFileAssetId: Guid.NewGuid(),
            KeysHandedOverDate: new DateOnly(2026, 11, 18),
            FinalPaymentCleared: false,
            ReturnReason: status == HandoverStatus.ReturnedForRectification ? "Fix items" : null,
            submittedAt,
            AcceptedByOwnerAt: null,
            AcknowledgedByOwnerUserId: null,
            IsFinalLocked: false,
            RowVersion: 2,
            Now,
            Checklist:
            [
                new HandoverChecklistItem(Guid.NewGuid(), "KEYS", "Keys", true, true, Now)
            ],
            PrivateDocuments:
            [
                new HandoverPackageDocument(
                    Guid.NewGuid(), "CompletionCertificate", "org/proj/private/cert.pdf",
                    "application/pdf", 1000)
            ]);
}
