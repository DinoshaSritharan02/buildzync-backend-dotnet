using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M8-01 — versioned handover package, PM publish, Owner return/ack.
/// Acceptance: no upload-only publish; rejected revision; private documents.
/// </summary>
public class HandoverServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Upload_Alone_Does_Not_Publish()
    {
        var draft = HandoverService.CreateDraft(Pm(), ProjectId, Now).Value!;
        var withDocs = AttachBothDocs(draft);

        var publish = HandoverService.PublishToOwner(Pm(), withDocs, Now.AddMinutes(1));
        Assert.False(publish.IsSuccess);
        Assert.Equal(HandoverErrorCode.ChecklistIncomplete, publish.Error!.Code);

        var emptyDocs = HandoverService.CreateDraft(Pm(), ProjectId, Now).Value!;
        emptyDocs = CompleteAllChecklist(emptyDocs);
        var uploadOnly = HandoverService.PublishToOwner(Pm(), emptyDocs, Now.AddMinutes(1));
        Assert.False(uploadOnly.IsSuccess);
        Assert.Equal(HandoverErrorCode.UploadNotPublish, uploadOnly.Error!.Code);
    }

    [Fact]
    public void Assembled_Package_Publishes_Then_Owner_Can_Return_And_Open_Revision()
    {
        var ready = AssembleReadyPackage();
        var published = HandoverService.PublishToOwner(Pm(), ready, Now.AddHours(1)).Value!;

        Assert.Equal(HandoverStatus.SubmittedToOwner, published.Package.Status);
        Assert.Equal(HandoverEventType.Submitted, published.Event.EventType);

        var returned = HandoverService.OwnerReturn(
            Owner(), published.Package, "Missing snag closeout photos", Now.AddHours(2)).Value!;

        Assert.Equal(HandoverStatus.ReturnedForRectification, returned.Package.Status);
        Assert.Equal(HandoverEventType.Returned, returned.Event.EventType);

        var revision = HandoverService.OpenCorrectionRevision(
            Pm(), returned.Package, Now.AddHours(3)).Value!;

        Assert.Equal(2, revision.PackageVersion);
        Assert.Equal(HandoverStatus.Draft, revision.Status);
        Assert.Empty(revision.PrivateDocuments);
        Assert.All(revision.Checklist, c => Assert.False(c.IsCompleted));
        Assert.NotEqual(published.Package.Id, revision.Id);
    }

    [Fact]
    public void Owner_Acknowledge_After_Publish()
    {
        var ready = AssembleReadyPackage();
        var published = HandoverService.PublishToOwner(Pm(), ready, Now.AddHours(1)).Value!;

        var ack = HandoverService.OwnerAcknowledge(
            Owner(), published.Package, Now.AddHours(2)).Value!;

        Assert.Equal(HandoverStatus.AcceptedCompleted, ack.Package.Status);
        Assert.Equal(OwnerId, ack.Package.AcknowledgedByOwnerUserId);
        Assert.Equal(HandoverEventType.OwnerAcknowledged, ack.Event.EventType);
    }

    [Fact]
    public void Private_Document_ObjectKey_Cannot_Be_Owner_Projected()
    {
        var draft = HandoverService.CreateDraft(Pm(), ProjectId, Now).Value!;
        var withDoc = HandoverService.AttachPrivateDocument(
            Pm(), draft, "CompletionCertificate", "org/proj/handover/cert.pdf",
            "application/pdf", 10_000).Value!;

        var denied = HandoverService.DenyPrivateDocumentProjection(withDoc.PrivateDocuments[0]);
        Assert.False(denied.IsSuccess);
        Assert.Equal(HandoverErrorCode.PrivateDocumentDenied, denied.Error!.Code);
    }

    [Fact]
    public void Public_Url_Attachment_Is_Forbidden()
    {
        var draft = HandoverService.CreateDraft(Pm(), ProjectId, Now).Value!;
        var result = HandoverService.AttachPrivateDocument(
            Pm(), draft, "WarrantyPack", "https://cdn.example/warranty.pdf",
            "application/pdf", 10_000);

        Assert.False(result.IsSuccess);
        Assert.Equal(HandoverErrorCode.PublicUrlForbidden, result.Error!.Code);
    }

    [Fact]
    public void Return_Requires_Reason()
    {
        var ready = AssembleReadyPackage();
        var published = HandoverService.PublishToOwner(Pm(), ready, Now.AddHours(1)).Value!;

        var missing = HandoverService.OwnerReturn(Owner(), published.Package, "  ", Now.AddHours(2));
        Assert.False(missing.IsSuccess);
        Assert.Equal(HandoverErrorCode.ReturnReasonRequired, missing.Error!.Code);
    }

    private static DigitalHandover AssembleReadyPackage()
    {
        var draft = HandoverService.CreateDraft(Pm(), ProjectId, Now).Value!;
        var withDocs = AttachBothDocs(draft);
        return CompleteAllChecklist(withDocs);
    }

    private static DigitalHandover AttachBothDocs(DigitalHandover package)
    {
        var withCert = HandoverService.AttachPrivateDocument(
            Pm(), package, "CompletionCertificate", "org/proj/handover/cert.pdf",
            "application/pdf", 12_000).Value!;
        return HandoverService.AttachPrivateDocument(
            Pm(), withCert, "WarrantyPack", "org/proj/handover/warranty.pdf",
            "application/pdf", 20_000).Value!;
    }

    private static DigitalHandover CompleteAllChecklist(DigitalHandover package)
    {
        var current = package;
        foreach (var code in HandoverService.DefaultChecklistCodes)
            current = HandoverService.CompleteChecklistItem(Pm(), current, code, Now).Value!;
        return current;
    }

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
}
