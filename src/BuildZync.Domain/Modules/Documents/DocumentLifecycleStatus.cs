namespace BuildZync.Domain.Modules.Documents;

/// <summary>DB v3.2 T38 <c>project_documents.status</c>.</summary>
public enum DocumentLifecycleStatus
{
    Current = 0,
    Superseded = 1,
    Void = 2
}
