using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic documents for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticDocumentFixture
{
    public static readonly Guid InternalDocumentId =
        Guid.Parse("e1111111-1111-4111-8111-111111111111");

    public static readonly Guid PublishedDocumentId =
        Guid.Parse("e2222222-2222-4222-8222-222222222222");

    public static readonly Guid InternalRevisionId =
        Guid.Parse("e3333333-3333-4333-8333-333333333333");

    public static readonly Guid PublishedRevisionId =
        Guid.Parse("e4444444-4444-4444-8444-444444444444");

    public static readonly Guid MunicipalPermitDocumentId =
        Guid.Parse("e7777777-7777-4777-8777-777777777777");

    public static readonly Guid MunicipalPermitRevisionId =
        Guid.Parse("e8888888-8888-4888-8888-888888888888");

    public static readonly DateTimeOffset SeedAt =
        DateTimeOffset.Parse("2026-11-20T10:00:00Z");

    public static ProjectDocument InternalDocument { get; } = new(
        InternalDocumentId,
        SyntheticFixtureIds.ProjectId,
        DocumentCategory.ArchitecturalDrawing,
        "Foundation Plan (internal)",
        "DRW-FND-01",
        "Rev-A",
        DocumentLifecycleStatus.Current,
        SyntheticFixtureIds.ContractorPmUserId,
        RequiresOwnerAcknowledgement: false,
        AcknowledgedByOwnerAt: null,
        OwnerPublicationStatus.Internal,
        SeedAt,
        SeedAt);

    public static DocumentRevision InternalRevision { get; } = new(
        InternalRevisionId,
        InternalDocumentId,
        SyntheticFixtureIds.ProjectId,
        "Rev-A",
        Guid.Parse("e5555555-5555-4555-8555-555555555555"),
        "org/proj/docs/fnd-rev-a.pdf",
        "application/pdf",
        12_000,
        SyntheticFixtureIds.ContractorPmUserId,
        DocumentReviewState.Draft,
        DocumentPublicationState.Internal,
        PublishedByPmUserId: null,
        PublishedAt: null,
        AcknowledgedByOwnerAt: null,
        SeedAt);

    public static ProjectDocument PublishedDocument { get; } = new(
        PublishedDocumentId,
        SyntheticFixtureIds.ProjectId,
        DocumentCategory.MepPlan,
        "Ground Floor Electrical",
        "DRW-ELE-002",
        "Rev-01",
        DocumentLifecycleStatus.Current,
        SyntheticFixtureIds.ContractorPmUserId,
        RequiresOwnerAcknowledgement: true,
        AcknowledgedByOwnerAt: null,
        OwnerPublicationStatus.Published,
        SeedAt,
        SeedAt.AddHours(1));

    public static DocumentRevision PublishedRevision { get; } = new(
        PublishedRevisionId,
        PublishedDocumentId,
        SyntheticFixtureIds.ProjectId,
        "Rev-01",
        Guid.Parse("e6666666-6666-4666-8666-666666666666"),
        "org/proj/docs/ele-rev-01.pdf",
        "application/pdf",
        10_000,
        SyntheticFixtureIds.ContractorPmUserId,
        DocumentReviewState.Reviewed,
        DocumentPublicationState.Published,
        PublishedByPmUserId: SyntheticFixtureIds.ContractorPmUserId,
        PublishedAt: SeedAt.AddHours(1),
        AcknowledgedByOwnerAt: null,
        SeedAt);

    public static ProjectDocument MunicipalPermitDocument { get; } = new(
        MunicipalPermitDocumentId,
        SyntheticFixtureIds.ProjectId,
        DocumentCategory.MunicipalPermit,
        "CMC Building Permit",
        "PERMIT-CMC-01",
        "Rev-01",
        DocumentLifecycleStatus.Current,
        SyntheticFixtureIds.ContractorPmUserId,
        RequiresOwnerAcknowledgement: false,
        AcknowledgedByOwnerAt: null,
        OwnerPublicationStatus.Internal,
        SeedAt,
        SeedAt);

    public static DocumentRevision MunicipalPermitRevision { get; } = new(
        MunicipalPermitRevisionId,
        MunicipalPermitDocumentId,
        SyntheticFixtureIds.ProjectId,
        "Rev-01",
        Guid.Parse("e9999999-9999-4999-8999-999999999999"),
        "org/proj/docs/cmc-permit.pdf",
        "application/pdf",
        8_000,
        SyntheticFixtureIds.ContractorPmUserId,
        DocumentReviewState.Reviewed,
        DocumentPublicationState.Internal,
        PublishedByPmUserId: null,
        PublishedAt: null,
        AcknowledgedByOwnerAt: null,
        SeedAt);
}
