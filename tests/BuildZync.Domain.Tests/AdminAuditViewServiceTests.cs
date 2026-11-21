using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Domain.Tests;

/// <summary>M7-05 — immutable Admin audit history views.</summary>
public class AdminAuditViewServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");
    private static readonly Guid SubjectId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

    [Fact]
    public void History_Is_Append_Only_And_Ordered()
    {
        var e1 = Event("PUBLISH", Now, Guid.Parse("11111111-1111-4111-8111-111111111111"));
        var e2 = Event("RETRY_SUCCESS", Now.AddMinutes(1), Guid.Parse("22222222-2222-4222-8222-222222222222"));

        var history = AdminAuditViewService.Append(Admin(), [], e1).Value!;
        history = AdminAuditViewService.Append(Admin(), history, e2).Value!;

        var view = AdminAuditViewService.ListImmutableHistory(Admin(), history, SubjectId).Value!;
        Assert.Equal(2, view.Count);
        Assert.Equal(e1.Id, view[0].Id);
        Assert.Equal(e2.Id, view[1].Id);

        var dup = AdminAuditViewService.Append(Admin(), history, e1);
        Assert.False(dup.IsSuccess);
    }

    [Fact]
    public void Mutation_Of_Existing_Audit_Row_Is_Rejected()
    {
        var original = Event("PUBLISH", Now, Guid.Parse("11111111-1111-4111-8111-111111111111"));
        var rewrite = original with { Summary = "tampered" };

        var result = AdminAuditViewService.RejectMutation(original, rewrite);
        Assert.False(result.IsSuccess);
        Assert.Equal(AdminGovernanceErrorCode.AuditImmutable, result.Error!.Code);
    }

    [Fact]
    public void Non_Admin_Cannot_List_Audit_History()
    {
        var result = AdminAuditViewService.ListImmutableHistory(
            new ActorContext(
                Guid.Parse("44444444-4444-4444-8444-444444444444"),
                ActorRole.ContractorPm,
                null,
                [],
                false),
            [Event("PUBLISH", Now, Guid.NewGuid())]);

        Assert.Equal(AdminGovernanceErrorCode.ActorNotInScope, result.Error!.Code);
    }

    private static AdminAuditEvent Event(string action, DateTimeOffset at, Guid id) =>
        new(
            id,
            AdminAuditCategory.AnnouncementPublish,
            action,
            Guid.Parse("99999999-9999-4999-8999-999999999999"),
            SubjectId,
            1,
            $"{action} summary",
            at);

    private static ActorContext Admin() =>
        new(
            Guid.Parse("99999999-9999-4999-8999-999999999999"),
            ActorRole.PlatformAdmin,
            null,
            [],
            MfaVerified: true);
}
