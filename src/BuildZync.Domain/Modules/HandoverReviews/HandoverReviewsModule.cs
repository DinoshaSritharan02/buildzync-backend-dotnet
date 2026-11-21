namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>
/// Digital handover package publication and Owner acknowledgement (M8).
/// M8-01: <see cref="HandoverService"/> — versioned checklist/package, PM publish, Owner return/ack.
/// M8-04: <see cref="ProjectCompletionService"/> — handover → Completed with milestone/issue/finance gates;
/// no premature COMPLETE; final revision immutable; append-only audit.
/// </summary>
public static class HandoverReviewsModule
{
    public const string Name = "HandoverReviews";
    public const string OwnerDeveloper = "Dev2";
}
