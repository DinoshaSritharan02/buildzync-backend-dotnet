using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic handover packages for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticHandoverFixture
{
    public static readonly Guid DraftHandoverId =
        Guid.Parse("b0111111-1111-4111-8111-111111111111");

    public static readonly Guid SubmittedHandoverId =
        Guid.Parse("b0222222-2222-4222-8222-222222222222");

    public static readonly Guid AcceptedHandoverId =
        Guid.Parse("b0555555-5555-4555-8555-555555555555");

    public static readonly Guid CompletionAssetId =
        Guid.Parse("b0333333-3333-4333-8333-333333333333");

    public static readonly Guid WarrantyAssetId =
        Guid.Parse("b0444444-4444-4444-8444-444444444444");

    public static IReadOnlyList<DigitalHandover> SeedPackages { get; } =
    [
        new(
            DraftHandoverId,
            SyntheticFixtureIds.ProjectId,
            HandoverStatus.Draft,
            PackageVersion: 1,
            SyntheticFixtureIds.ContractorPmUserId,
            CompletionFileAssetId: null,
            WarrantyFileAssetId: null,
            KeysHandedOverDate: null,
            FinalPaymentCleared: false,
            ReturnReason: null,
            SubmittedAt: null,
            AcceptedByOwnerAt: null,
            AcknowledgedByOwnerUserId: null,
            IsFinalLocked: false,
            RowVersion: 1,
            DateTimeOffset.Parse("2026-11-20T11:00:00Z"),
            Checklist: HandoverService.DefaultChecklistCodes
                .Select(code => new HandoverChecklistItem(
                    Guid.NewGuid(), code, code, IsRequired: true, IsCompleted: false, CompletedAt: null))
                .ToList(),
            PrivateDocuments: []),
        new(
            SubmittedHandoverId,
            SyntheticFixtureIds.ProjectId,
            HandoverStatus.SubmittedToOwner,
            PackageVersion: 1,
            SyntheticFixtureIds.ContractorPmUserId,
            CompletionAssetId,
            WarrantyAssetId,
            KeysHandedOverDate: new DateOnly(2026, 11, 22),
            FinalPaymentCleared: false,
            ReturnReason: null,
            SubmittedAt: DateTimeOffset.Parse("2026-11-22T16:00:00Z"),
            AcceptedByOwnerAt: null,
            AcknowledgedByOwnerUserId: null,
            IsFinalLocked: false,
            RowVersion: 6,
            DateTimeOffset.Parse("2026-11-21T11:00:00Z"),
            Checklist: HandoverService.DefaultChecklistCodes
                .Select(code => new HandoverChecklistItem(
                    Guid.NewGuid(), code, code, IsRequired: true, IsCompleted: true,
                    CompletedAt: DateTimeOffset.Parse("2026-11-22T12:00:00Z")))
                .ToList(),
            PrivateDocuments:
            [
                new(CompletionAssetId, "CompletionCertificate", "org/proj/handover/completion.pdf",
                    "application/pdf", 12_000),
                new(WarrantyAssetId, "WarrantyPack", "org/proj/handover/warranty.pdf",
                    "application/pdf", 9_000)
            ]),
        new(
            AcceptedHandoverId,
            SyntheticFixtureIds.ProjectId,
            HandoverStatus.AcceptedCompleted,
            PackageVersion: 2,
            SyntheticFixtureIds.ContractorPmUserId,
            CompletionAssetId,
            WarrantyAssetId,
            KeysHandedOverDate: new DateOnly(2026, 11, 23),
            FinalPaymentCleared: true,
            ReturnReason: null,
            SubmittedAt: DateTimeOffset.Parse("2026-11-23T10:00:00Z"),
            AcceptedByOwnerAt: DateTimeOffset.Parse("2026-11-23T15:00:00Z"),
            AcknowledgedByOwnerUserId: SyntheticFixtureIds.OwnerUserId,
            IsFinalLocked: false,
            RowVersion: 8,
            DateTimeOffset.Parse("2026-11-21T12:00:00Z"),
            Checklist: HandoverService.DefaultChecklistCodes
                .Select(code => new HandoverChecklistItem(
                    Guid.NewGuid(), code, code, IsRequired: true, IsCompleted: true,
                    CompletedAt: DateTimeOffset.Parse("2026-11-23T09:00:00Z")))
                .ToList(),
            PrivateDocuments:
            [
                new(CompletionAssetId, "CompletionCertificate", "org/proj/handover/completion.pdf",
                    "application/pdf", 12_000),
                new(WarrantyAssetId, "WarrantyPack", "org/proj/handover/warranty.pdf",
                    "application/pdf", 9_000)
            ])
    ];
}
