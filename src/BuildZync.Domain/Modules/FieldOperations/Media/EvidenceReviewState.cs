namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>DB v3.2 T62 <c>task_evidence.review_state</c>.</summary>
public enum EvidenceReviewState
{
    Submitted = 0,
    Returned = 1,
    Reviewed = 2,
    Published = 3,
    Withdrawn = 4
}
