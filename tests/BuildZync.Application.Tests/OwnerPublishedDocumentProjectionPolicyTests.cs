using BuildZync.Application.Features.Documents;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Application.Tests;

/// <summary>M6-05 — Owner published-only document projections; unpublished never appear.</summary>
public class OwnerPublishedDocumentProjectionPolicyTests
{
    private readonly OwnerPublishedDocumentProjectionPolicy _policy = new();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Published_Revision_Projects_Without_ObjectKey()
    {
        var (document, revision) = PublishedPair();

        var dto = _policy.Project(ActiveProjectSyntheticFixture.Owner(), document, revision);

        Assert.NotNull(dto);
        Assert.Equal(document.Id, dto!.DocumentId);
        Assert.Equal("Rev-01", dto.RevisionLabel);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedDocumentDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(DocumentRevisionSummaryDto)));
    }

    [Fact]
    public void Unpublished_And_Withdrawn_Never_Appear()
    {
        var internalDoc = new ProjectDocument(
            Guid.NewGuid(), SyntheticFixtureIds.ProjectId, DocumentCategory.ArchitecturalDrawing,
            "Draft Sheet", "DRW-01", "Rev-01", DocumentLifecycleStatus.Current,
            SyntheticFixtureIds.ContractorPmUserId, false, null,
            OwnerPublicationStatus.Internal, Now, Now);

        var internalRev = new DocumentRevision(
            Guid.NewGuid(), internalDoc.Id, SyntheticFixtureIds.ProjectId, "Rev-01",
            Guid.NewGuid(), "org/proj/private.pdf", "application/pdf", 1000,
            SyntheticFixtureIds.ContractorPmUserId, DocumentReviewState.Draft,
            DocumentPublicationState.Internal, null, null, null, Now);

        Assert.Null(_policy.Project(ActiveProjectSyntheticFixture.Owner(), internalDoc, internalRev));

        var (publishedDoc, publishedRev) = PublishedPair();
        var withdrawnDoc = publishedDoc with { OwnerPublicationStatus = OwnerPublicationStatus.Withdrawn };
        var withdrawnRev = publishedRev with { PublicationState = DocumentPublicationState.Withdrawn };

        Assert.Null(_policy.Project(ActiveProjectSyntheticFixture.Owner(), withdrawnDoc, withdrawnRev));
    }

    [Fact]
    public void Summary_Marks_PublishedToOwner()
    {
        var (document, revision) = PublishedPair();
        var dto = _policy.Project(ActiveProjectSyntheticFixture.Owner(), document, revision)!;
        var summary = _policy.ToSummary(dto);

        Assert.True(summary.PublishedToOwner);
        Assert.Equal(dto.Title, summary.Title);
    }

    private static (ProjectDocument Document, DocumentRevision Revision) PublishedPair()
    {
        var documentId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var revisionId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");

        var document = new ProjectDocument(
            documentId,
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
            Now,
            Now);

        var revision = new DocumentRevision(
            revisionId,
            documentId,
            SyntheticFixtureIds.ProjectId,
            "Rev-01",
            Guid.NewGuid(),
            "org/proj/docs/rev01.pdf",
            "application/pdf",
            10_000,
            SyntheticFixtureIds.ContractorPmUserId,
            DocumentReviewState.Reviewed,
            DocumentPublicationState.Published,
            SyntheticFixtureIds.ContractorPmUserId,
            Now,
            null,
            Now);

        return (document, revision);
    }
}
