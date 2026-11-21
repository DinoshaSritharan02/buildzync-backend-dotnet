using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Domain.Tests;

/// <summary>M5-02 — media intent, file validation, private access, retry without false submit.</summary>
public class EvidenceMediaServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid TaskId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid SupervisorId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void CreateIntent_Rejects_Invalid_Type_And_Oversized_File()
    {
        var actor = Supervisor();

        var badType = EvidenceMediaService.CreateUploadIntent(
            actor, ProjectId, TaskId, "application/zip", 1024, Now);
        Assert.False(badType.IsSuccess);
        Assert.Equal(MediaErrorCode.InvalidFileType, badType.Error!.Code);

        var tooBig = EvidenceMediaService.CreateUploadIntent(
            actor, ProjectId, TaskId, "image/jpeg", MediaValidationRules.MaxEvidenceBytes + 1, Now);
        Assert.False(tooBig.IsSuccess);
        Assert.Equal(MediaErrorCode.FileTooLarge, tooBig.Error!.Code);
    }

    [Fact]
    public void Retry_Upload_Does_Not_Create_Evidence_Submit()
    {
        var actor = Supervisor();
        var intent = EvidenceMediaService.CreateUploadIntent(
            actor, ProjectId, TaskId, "image/jpeg", 2048, Now).Value!;

        var retried = EvidenceMediaService.RetryUploadIntent(intent).Value!;
        Assert.Equal(2, retried.AttemptCount);
        Assert.Equal(MediaUploadIntentStatus.Pending, retried.Status);

        // Still no evidence until explicit submit after complete.
        var completed = EvidenceMediaService.CompleteUpload(
            retried, "org/proj/tasks/photo-1.jpg", "abc", FileAccessClass.SupervisorInternal, OrgId, Now);
        Assert.True(completed.IsSuccess);

        var evidence = EvidenceMediaService.SubmitTaskEvidence(
            actor,
            completed.Value!.Intent,
            completed.Value.Asset,
            TaskId,
            evidenceVersion: 1,
            Now,
            existingForIntent: []);

        Assert.True(evidence.IsSuccess);
        Assert.Equal(EvidenceReviewState.Submitted, evidence.Value!.ReviewState);
        Assert.Equal(intent.Id, evidence.Value.UploadIntentId);
    }

    [Fact]
    public void Second_Submit_For_Same_Intent_Is_False_Submit_Rejected()
    {
        var actor = Supervisor();
        var intent = EvidenceMediaService.CreateUploadIntent(
            actor, ProjectId, TaskId, "image/png", 1024, Now).Value!;
        var completed = EvidenceMediaService.CompleteUpload(
            intent, "org/proj/tasks/photo-2.png", "def", FileAccessClass.SupervisorInternal, OrgId, Now).Value!;

        var first = EvidenceMediaService.SubmitTaskEvidence(
            actor, completed.Intent, completed.Asset, TaskId, 1, Now, []).Value!;

        var second = EvidenceMediaService.SubmitTaskEvidence(
            actor, completed.Intent, completed.Asset, TaskId, 1, Now, [first]);

        Assert.False(second.IsSuccess);
        Assert.Equal(MediaErrorCode.EvidenceAlreadySubmitted, second.Error!.Code);
    }

    [Fact]
    public void Unauthorized_Download_Is_Rejected()
    {
        var asset = new FileAsset(
            Guid.NewGuid(), ProjectId, OrgId, SupervisorId,
            "org/proj/private.jpg", "image/jpeg", 1000, "hash",
            FileAccessClass.ContractorPrivate, FileStorageState.Active, Now);

        var owner = new ActorContext(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
        var denied = PrivateObjectAccessPolicy.AuthorizeDownload(owner, asset, Now);

        Assert.False(denied.IsSuccess);
        Assert.Equal(MediaErrorCode.UnauthorizedDownload, denied.Error!.Code);
    }

    [Fact]
    public void Owner_Can_Download_OwnerPublished_With_Grant()
    {
        var asset = new FileAsset(
            Guid.NewGuid(), ProjectId, OrgId, SupervisorId,
            "org/proj/published.jpg", "image/jpeg", 1000, "hash",
            FileAccessClass.OwnerPublished, FileStorageState.Active, Now);

        var owner = new ActorContext(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
        var grant = PrivateObjectAccessPolicy.AuthorizeDownload(owner, asset, Now);

        Assert.True(grant.IsSuccess);
        Assert.Equal(owner.UserId, grant.Value!.ActorUserId);
        Assert.True(grant.Value.ExpiresAt > Now);
    }

    [Fact]
    public void Public_Url_Access_Is_Forbidden()
    {
        var rejected = PrivateObjectAccessPolicy.RejectPublicUrlAccess(
            "https://cdn.example.com/evidence.jpg");

        Assert.False(rejected.IsSuccess);
        Assert.Equal(MediaErrorCode.PublicUrlForbidden, rejected.Error!.Code);
    }

    [Fact]
    public void CompleteUpload_Rejects_Http_ObjectKey()
    {
        var actor = Supervisor();
        var intent = EvidenceMediaService.CreateUploadIntent(
            actor, ProjectId, TaskId, "image/jpeg", 1024, Now).Value!;

        var result = EvidenceMediaService.CompleteUpload(
            intent,
            "https://evil.example/leak.jpg",
            "hash",
            FileAccessClass.SupervisorInternal,
            OrgId,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaErrorCode.PublicUrlForbidden, result.Error!.Code);
    }

    [Fact]
    public void Unassigned_Supervisor_Cannot_Create_Intent()
    {
        var actor = new ActorContext(
            SupervisorId, ActorRole.SiteSupervisor, OrgId, AssignedProjectIds: [], false);

        var result = EvidenceMediaService.CreateUploadIntent(
            actor, ProjectId, TaskId, "image/jpeg", 1024, Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaErrorCode.ActorNotInScope, result.Error!.Code);
    }

    private static ActorContext Supervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor, OrgId, [ProjectId], false);
}
