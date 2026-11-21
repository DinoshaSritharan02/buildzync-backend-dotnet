namespace BuildZync.Domain.Modules.Documents;

/// <summary>DB v3.2 T71 <c>document_revisions.review_state</c>.</summary>
public enum DocumentReviewState
{
    Draft = 0,
    Submitted = 1,
    Reviewed = 2,
    Returned = 3
}
