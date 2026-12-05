using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M5-14 media ACL and AI permission boundaries. No storage mutation and no provider call.
/// </summary>
public class M5MediaAndAiBoundaryTests
{
    private static readonly Guid ProjectA = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid ProjectB = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid OrgA = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly Guid OrgB = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");
    private static readonly Guid SupervisorId = Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee");
    private static readonly Guid PmId = Guid.Parse("ffffffff-ffff-4fff-8fff-ffffffffffff");
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid AdminId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T08:00:00Z");

    [Fact]
    public void Supervisor_on_another_project_and_a_revoked_assignment_cannot_read_or_upload()
    {
        var asset = InternalAsset(ProjectA, OrgA);
        var otherProject = Supervisor([ProjectB]);
        var revoked = Supervisor([]);

        Assert.False(PrivateObjectAccessPolicy.CanRead(otherProject, asset));
        Assert.False(PrivateObjectAccessPolicy.CanRead(revoked, asset));
        Assert.Equal(
            MediaErrorCode.UnauthorizedDownload,
            PrivateObjectAccessPolicy.AuthorizeDownload(revoked, asset, Now).Error!.Code);
        Assert.Equal(
            MediaErrorCode.ActorNotInScope,
            EvidenceMediaService.CreateUploadIntent(otherProject, ProjectA, null, "image/jpeg", 1024, Now).Error!.Code);
        Assert.Equal(
            MediaErrorCode.ActorNotInScope,
            EvidenceMediaService.CreateUploadIntent(revoked, ProjectA, null, "image/jpeg", 1024, Now).Error!.Code);
    }

    [Fact]
    public void Owner_reads_published_media_only_and_private_drafts_stay_hidden()
    {
        var owner = new ActorContext(OwnerId, ActorRole.ProjectOwner, null, [ProjectA], false);
        var published = Asset(FileAccessClass.OwnerPublished, ProjectA, OrgA, SupervisorId);
        var draft = Asset(FileAccessClass.SupervisorInternal, ProjectA, OrgA, SupervisorId);
        var someoneElsesPrivate = Asset(FileAccessClass.OwnerPrivate, ProjectA, OrgA, SupervisorId);

        Assert.True(PrivateObjectAccessPolicy.AuthorizeDownload(owner, published, Now).IsSuccess);
        Assert.False(PrivateObjectAccessPolicy.CanRead(owner, draft));
        Assert.False(PrivateObjectAccessPolicy.CanRead(owner, someoneElsesPrivate));
    }

    [Fact]
    public void Pm_cannot_read_another_firm_or_another_project()
    {
        var pm = new ActorContext(PmId, ActorRole.ContractorPm, OrgA, [ProjectA], false);
        var otherFirm = Asset(FileAccessClass.ContractorPrivate, ProjectA, OrgB, SupervisorId);
        var otherProject = Asset(FileAccessClass.SupervisorInternal, ProjectB, OrgA, SupervisorId);
        var ownProject = Asset(FileAccessClass.ContractorPrivate, ProjectA, OrgA, SupervisorId);

        Assert.False(PrivateObjectAccessPolicy.CanRead(pm, otherFirm));
        Assert.False(PrivateObjectAccessPolicy.CanRead(pm, otherProject));
        Assert.True(PrivateObjectAccessPolicy.CanRead(pm, ownProject));
        Assert.Equal(
            MediaErrorCode.ActorNotInScope,
            EvidenceMediaService.CreateUploadIntent(
                new ActorContext(PmId, ActorRole.ContractorPm, OrgA, [], false),
                ProjectA,
                null,
                "image/jpeg",
                1024,
                Now).Error!.Code);
    }

    [Fact]
    public void Admin_cannot_read_project_media_and_a_storage_key_is_not_authority()
    {
        var admin = new ActorContext(AdminId, ActorRole.PlatformAdmin, null, [], true);
        var projectFile = Asset(FileAccessClass.AdminGovernance, ProjectA, OrgA, SupervisorId);
        var governanceFile = Asset(FileAccessClass.AdminGovernance, null, null, AdminId);
        var grant = PrivateObjectAccessPolicy.AuthorizeDownload(admin, governanceFile, Now);

        Assert.False(PrivateObjectAccessPolicy.CanRead(admin, projectFile));
        Assert.False(PrivateObjectAccessPolicy.CanRead(
            new ActorContext(AdminId, ActorRole.PlatformAdmin, null, [], false),
            governanceFile));
        Assert.True(grant.IsSuccess);
        Assert.DoesNotContain(
            typeof(ObjectAccessGrant).GetProperties(),
            property => property.Name.Contains("ObjectKey", StringComparison.Ordinal)
                || property.Name.Contains("Url", StringComparison.Ordinal));
        Assert.Equal(
            MediaErrorCode.PublicUrlForbidden,
            PrivateObjectAccessPolicy.RejectPublicUrlAccess("private/projects/a/evidence.jpg").Error!.Code);
    }

    [Fact]
    public void Returned_report_history_stays_and_a_second_publish_is_rejected()
    {
        var returned = new DailySiteReport(
            Guid.Parse("33333333-3333-4333-8333-333333333333"),
            ProjectA,
            new DateOnly(2026, 11, 26),
            SupervisorId,
            DailyReportStatus.Returned,
            WeatherCondition.SunnyClear,
            "Poured the slab.",
            4,
            1,
            Now,
            ReturnReason: "Add the delay note.");
        var supervisor = Supervisor([ProjectA]);
        var correction = DailyReportReviewService.OpenCorrectionDraft(supervisor, returned, Now).Value!;
        var published = returned with
        {
            Status = DailyReportStatus.Published,
            PublishedAt = Now,
            PublishedByPmUserId = PmId
        };

        Assert.Equal(DailyReportStatus.Returned, returned.Status);
        Assert.NotEqual(returned.Id, correction.Id);
        Assert.Equal(returned.VersionNo + 1, correction.VersionNo);
        Assert.Null(correction.PublishedAt);
        Assert.Equal(
            FieldOperationsErrorCode.InvalidReportState,
            DailyReportReviewService.Publish(
                new ActorContext(PmId, ActorRole.ContractorPm, OrgA, [ProjectA], false),
                published,
                published.RowVersion,
                Now).Error!.Code);
    }

    [Fact]
    public void M5_ai_features_stay_unconfigured_and_cannot_publish()
    {
        foreach (var feature in new[]
        {
            FieldAiFeatures.VoiceDailyLogDraft,
            FieldAiFeatures.ChatFormalization,
            FieldAiFeatures.VisualMilestonePrecheck
        })
        {
            var decision = AiPermissionBoundary.Evaluate(feature);
            Assert.False(AiPermissionBoundary.MayInvokeProvider(feature));
            Assert.False(AiPermissionBoundary.ProductionProviderConfigured);
            Assert.Equal("unconfigured", decision.ProviderState);
            Assert.False(decision.MaySubmitDailyLog);
            Assert.False(decision.MayPublishEvidence);
            Assert.False(decision.MaySendMessage);
            Assert.False(decision.MayApproveMilestone);
            Assert.True(decision.HumanReviewRequired);
            Assert.True(decision.SourceKeptDistinctFromOutput);
        }
    }

    private static ActorContext Supervisor(IReadOnlyList<Guid> projects) =>
        new(SupervisorId, ActorRole.SiteSupervisor, OrgA, projects, false);

    private static FileAsset InternalAsset(Guid projectId, Guid orgId) =>
        Asset(FileAccessClass.SupervisorInternal, projectId, orgId, SupervisorId);

    private static FileAsset Asset(
        FileAccessClass accessClass,
        Guid? projectId,
        Guid? orgId,
        Guid uploadedBy) =>
        new(
            Guid.NewGuid(),
            projectId,
            orgId,
            uploadedBy,
            "private/object-key",
            "image/jpeg",
            1024,
            "hash",
            accessClass,
            FileStorageState.Active,
            Now);
}
