namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>PM marks one required checklist item complete on a Draft/Returned package.</summary>
public sealed record HandoverChecklistCompleteRequest(string ChecklistCode);
