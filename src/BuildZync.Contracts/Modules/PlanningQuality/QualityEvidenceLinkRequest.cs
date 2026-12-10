namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Link an existing task evidence row to a quality issue purpose (no object keys).</summary>
public sealed record QualityEvidenceLinkRequest(Guid EvidenceId);
