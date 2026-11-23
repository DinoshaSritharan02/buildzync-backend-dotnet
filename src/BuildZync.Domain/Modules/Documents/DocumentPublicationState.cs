namespace BuildZync.Domain.Modules.Documents;

/// <summary>DB v3.2 T71 <c>document_revisions.publication_state</c>. Upload ≠ Publish.</summary>
public enum DocumentPublicationState
{
    Internal = 0,
    Published = 1,
    Superseded = 2,
    Withdrawn = 3
}
