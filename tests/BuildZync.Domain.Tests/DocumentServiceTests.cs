using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Documents;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M6-05 — documents/drawings upload, revision, PM publish, access-filtered download, Owner ack.
/// Acceptance: Upload ≠ publish; prior revisions immutable; forbidden downloads.
/// </summary>
public class DocumentServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid SupervisorId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid OwnerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid AdminId = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Upload_Registers_Internal_Draft_Without_Publishing()
    {
        var result = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Ground Floor Electrical", "DRW-ELE-002",
            DocumentCategory.MepPlan, "Rev-01",
            "org/proj/docs/drw-ele-002-rev01.pdf", "application/pdf", 10_000,
            requiresOwnerAcknowledgement: true, Now, [], []);

        Assert.True(result.IsSuccess);
        Assert.Equal(OwnerPublicationStatus.Internal, result.Value!.Document.OwnerPublicationStatus);
        Assert.Equal(DocumentPublicationState.Internal, result.Value.Revision.PublicationState);
        Assert.Equal(DocumentReviewState.Draft, result.Value.Revision.ReviewState);
        Assert.Null(result.Value.Revision.PublishedAt);
        Assert.Empty(result.Value.PriorRevisions);
    }

    [Fact]
    public void Same_DocCode_Appends_Immutable_Prior_Revision()
    {
        var first = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Ground Floor Electrical", "DRW-ELE-002",
            DocumentCategory.MepPlan, "Rev-01",
            "org/proj/docs/rev01.pdf", "application/pdf", 10_000,
            false, Now, [], []).Value!;

        var second = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Ground Floor Electrical", "DRW-ELE-002",
            DocumentCategory.MepPlan, "Rev-02",
            "org/proj/docs/rev02.pdf", "application/pdf", 12_000,
            true, Now.AddHours(1),
            [first.Document], [first.Revision]).Value!;

        Assert.Equal(first.Document.Id, second.Document.Id);
        Assert.Equal("Rev-02", second.Document.CurrentRevisionLabel);
        Assert.Single(second.PriorRevisions);
        Assert.Equal("Rev-01", second.PriorRevisions[0].RevisionCode);
        Assert.Equal(DocumentPublicationState.Internal, second.PriorRevisions[0].PublicationState);
        Assert.Equal(DocumentPublicationState.Internal, second.Revision.PublicationState);
    }

    [Fact]
    public void Duplicate_Revision_Code_Is_Rejected()
    {
        var first = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Title", "DRW-01", DocumentCategory.ArchitecturalDrawing, "Rev-01",
            "org/proj/a.pdf", "application/pdf", 1000, false, Now, [], []).Value!;

        var dup = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Title", "DRW-01", DocumentCategory.ArchitecturalDrawing, "Rev-01",
            "org/proj/b.pdf", "application/pdf", 1000, false, Now,
            [first.Document], [first.Revision]);

        Assert.False(dup.IsSuccess);
        Assert.Equal(DocumentsErrorCode.DuplicateRevision, dup.Error!.Code);
    }

    [Fact]
    public void Publish_Requires_Reviewed_Upload_Is_Not_Publish()
    {
        var registered = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Title", "DRW-01", DocumentCategory.ArchitecturalDrawing, "Rev-01",
            "org/proj/a.pdf", "application/pdf", 1000, true, Now, [], []).Value!;

        var direct = DocumentService.PublishToOwner(
            Pm(), registered.Document, registered.Revision, [registered.Revision], Now.AddMinutes(5));

        Assert.False(direct.IsSuccess);
        Assert.Equal(DocumentsErrorCode.UploadNotPublish, direct.Error!.Code);

        var reviewed = DocumentService.MarkReviewed(Pm(), registered.Document, registered.Revision).Value!;
        var published = DocumentService.PublishToOwner(
            Pm(), registered.Document, reviewed, [reviewed], Now.AddMinutes(10));

        Assert.True(published.IsSuccess);
        Assert.Equal(OwnerPublicationStatus.Published, published.Value!.Document.OwnerPublicationStatus);
        Assert.Equal(DocumentPublicationState.Published, published.Value.Published.PublicationState);
        Assert.NotNull(published.Value.Published.PublishedAt);
    }

    [Fact]
    public void Publishing_New_Revision_Supersedes_Prior_Published()
    {
        var rev1 = ReadyPublished("Rev-01", Now);
        var rev2Register = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, rev1.Document.Title, rev1.Document.DocCode,
            rev1.Document.Category, "Rev-02",
            "org/proj/rev02.pdf", "application/pdf", 2000, true, Now.AddHours(2),
            [rev1.Document], [rev1.Revision]).Value!;

        var reviewed = DocumentService.MarkReviewed(Pm(), rev2Register.Document, rev2Register.Revision).Value!;
        var published = DocumentService.PublishToOwner(
            Pm(), rev2Register.Document, reviewed,
            [rev1.Revision, reviewed], Now.AddHours(3)).Value!;

        var superseded = published.AllRevisions.Single(r => r.RevisionCode == "Rev-01");
        Assert.Equal(DocumentPublicationState.Superseded, superseded.PublicationState);
        Assert.Equal(DocumentPublicationState.Published,
            published.AllRevisions.Single(r => r.RevisionCode == "Rev-02").PublicationState);
    }

    [Fact]
    public void Owner_And_Supervisor_Cannot_Download_Unpublished_Revision()
    {
        var registered = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Title", "DRW-01", DocumentCategory.SafetyManual, "Rev-01",
            "org/proj/a.pdf", "application/pdf", 1000, false, Now, [], []).Value!;

        var ownerDenied = DocumentAccessPolicy.AuthorizeDownload(
            Owner(), registered.Document, registered.Revision, Now);
        Assert.False(ownerDenied.IsSuccess);
        Assert.Equal(DocumentsErrorCode.ForbiddenDownload, ownerDenied.Error!.Code);

        var supervisorDenied = DocumentAccessPolicy.AuthorizeDownload(
            Supervisor(), registered.Document, registered.Revision, Now);
        Assert.False(supervisorDenied.IsSuccess);
        Assert.Equal(DocumentsErrorCode.ForbiddenDownload, supervisorDenied.Error!.Code);

        var pmAllowed = DocumentAccessPolicy.AuthorizeDownload(
            Pm(), registered.Document, registered.Revision, Now);
        Assert.True(pmAllowed.IsSuccess);
    }

    [Fact]
    public void Owner_Supervisor_Can_Download_Published_Admin_Cannot()
    {
        var published = ReadyPublished("Rev-01", Now);

        Assert.True(DocumentAccessPolicy.AuthorizeDownload(
            Owner(), published.Document, published.Revision, Now).IsSuccess);
        Assert.True(DocumentAccessPolicy.AuthorizeDownload(
            Supervisor(), published.Document, published.Revision, Now).IsSuccess);

        var admin = DocumentAccessPolicy.AuthorizeDownload(
            new ActorContext(AdminId, ActorRole.PlatformAdmin, null, [], true),
            published.Document, published.Revision, Now);
        Assert.False(admin.IsSuccess);
        Assert.Equal(DocumentsErrorCode.ForbiddenDownload, admin.Error!.Code);
    }

    [Fact]
    public void Public_Url_Download_Is_Forbidden()
    {
        var rejected = DocumentAccessPolicy.RejectPublicUrlAccess("https://cdn.example/drawing.pdf");
        Assert.False(rejected.IsSuccess);
        Assert.Equal(DocumentsErrorCode.PublicUrlForbidden, rejected.Error!.Code);

        var register = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Title", "DRW-01", DocumentCategory.ArchitecturalDrawing, "Rev-01",
            "https://evil.example/leak.pdf", "application/pdf", 1000, false, Now, [], []);
        Assert.False(register.IsSuccess);
        Assert.Equal(DocumentsErrorCode.PublicUrlForbidden, register.Error!.Code);
    }

    [Fact]
    public void Owner_Acknowledgement_After_Publish()
    {
        var published = ReadyPublished("Rev-01", Now, requiresAck: true);

        var ack = DocumentService.Acknowledge(
            Owner(), published.Document, published.Revision, Now.AddHours(1));

        Assert.True(ack.IsSuccess);
        Assert.NotNull(ack.Value!.Document.AcknowledgedByOwnerAt);
        Assert.NotNull(ack.Value.Revision.AcknowledgedByOwnerAt);
    }

    [Fact]
    public void Withdraw_Removes_From_Owner_Circulation()
    {
        var published = ReadyPublished("Rev-01", Now);
        var withdrawn = DocumentService.Withdraw(
            Pm(), published.Document, published.Revision, Now.AddHours(2)).Value!;

        Assert.Equal(OwnerPublicationStatus.Withdrawn, withdrawn.Document.OwnerPublicationStatus);
        Assert.Equal(DocumentPublicationState.Withdrawn, withdrawn.Revision.PublicationState);

        var ownerDenied = DocumentAccessPolicy.AuthorizeDownload(
            Owner(), withdrawn.Document, withdrawn.Revision, Now.AddHours(3));
        Assert.False(ownerDenied.IsSuccess);
    }

    [Fact]
    public void Supervisor_Cannot_Register_Documents()
    {
        var result = DocumentService.RegisterOrRevise(
            Supervisor(), ProjectId, "Title", "DRW-01", DocumentCategory.ArchitecturalDrawing, "Rev-01",
            "org/proj/a.pdf", "application/pdf", 1000, false, Now, [], []);

        Assert.False(result.IsSuccess);
        Assert.Equal(DocumentsErrorCode.ActorNotInScope, result.Error!.Code);
    }

    private static (ProjectDocument Document, DocumentRevision Revision) ReadyPublished(
        string revisionCode,
        DateTimeOffset at,
        bool requiresAck = false)
    {
        var registered = DocumentService.RegisterOrRevise(
            Pm(), ProjectId, "Ground Floor Electrical", "DRW-ELE-002",
            DocumentCategory.MepPlan, revisionCode,
            $"org/proj/docs/{revisionCode}.pdf", "application/pdf", 10_000,
            requiresAck, at, [], []).Value!;

        var reviewed = DocumentService.MarkReviewed(Pm(), registered.Document, registered.Revision).Value!;
        var published = DocumentService.PublishToOwner(
            Pm(), registered.Document, reviewed, [reviewed], at.AddMinutes(1)).Value!;

        return (published.Document, published.Published);
    }

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, Guid.Parse("22222222-2222-4222-8222-222222222222"),
            [ProjectId], false);

    private static ActorContext Supervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor,
            Guid.Parse("22222222-2222-4222-8222-222222222222"), [ProjectId], false);

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
}
