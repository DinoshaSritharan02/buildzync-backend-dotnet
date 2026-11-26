namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Supervisor completes/submits a task for PM review.
/// Requires a completed upload intent; upload retries alone never create evidence.
/// </summary>
public sealed record TaskCompleteRequest(
    Guid UploadIntentId,
    Guid FileAssetId,
    long ExpectedRowVersion,
    int? EvidenceVersion = null);
