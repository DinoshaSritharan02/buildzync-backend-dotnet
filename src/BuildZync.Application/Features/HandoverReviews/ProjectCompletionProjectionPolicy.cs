using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Application.Features.HandoverReviews;

/// <summary>M8-04 project completion summary projection.</summary>
public sealed class ProjectCompletionProjectionPolicy
{
    public ProjectCompletionSummaryDto Project(ProjectCompletionResult result) =>
        new(
            result.FinalHandoverPackage.ProjectId,
            result.FinalHandoverPackage.Id,
            result.FinalHandoverPackage.PackageVersion,
            result.LifecycleStatus.ToString(),
            result.Audit.OccurredAt,
            result.Audit.Summary);
}
