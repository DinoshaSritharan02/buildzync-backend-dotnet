using BuildZync.Application.Features.HandoverReviews;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Application.Tests;

/// <summary>M8-04 — project completion summary projection.</summary>
public class ProjectCompletionProjectionPolicyTests
{
    [Fact]
    public void Maps_Audit_And_Final_Package_Version()
    {
        var package = new DigitalHandover(
            Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee"),
            Guid.Parse("11111111-1111-4111-8111-111111111111"),
            HandoverStatus.AcceptedCompleted,
            PackageVersion: 2,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            new DateOnly(2026, 11, 18),
            FinalPaymentCleared: true,
            null,
            DateTimeOffset.Parse("2026-11-19T12:00:00Z"),
            DateTimeOffset.Parse("2026-11-19T14:00:00Z"),
            Guid.NewGuid(),
            IsFinalLocked: true,
            RowVersion: 5,
            DateTimeOffset.Parse("2026-11-19T10:00:00Z"),
            Checklist: [],
            PrivateDocuments: []);

        var result = new ProjectCompletionResult(
            ProjectLifecycleStatus.Completed,
            package,
            new HandoverEvent(
                Guid.NewGuid(), package.Id, package.ProjectId, HandoverEventType.Completed,
                Guid.NewGuid(), null, null, 2, DateTimeOffset.Parse("2026-11-19T15:00:00Z")),
            new ProjectCompletionAuditEvent(
                Guid.NewGuid(), package.ProjectId, package.Id, 2, Guid.NewGuid(),
                ProjectLifecycleStatus.Handover, ProjectLifecycleStatus.Completed,
                DateTimeOffset.Parse("2026-11-19T15:00:00Z"),
                "Project COMPLETE after handover v2"));

        var dto = new ProjectCompletionProjectionPolicy().Project(result);
        Assert.Equal("Completed", dto.LifecycleStatus);
        Assert.Equal(2, dto.FinalPackageVersion);
        Assert.Contains("COMPLETE", dto.AuditSummary, StringComparison.Ordinal);
    }
}
