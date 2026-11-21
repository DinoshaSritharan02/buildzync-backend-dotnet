namespace BuildZync.Domain.Modules.Documents;

/// <summary>
/// Versioned drawings/documents with PM publication gates (M6-05).
/// M6-05: <see cref="DocumentService"/> / <see cref="DocumentAccessPolicy"/> —
/// Upload ≠ Publish; prior revisions immutable; Owner/Supervisor published-only downloads; Owner acknowledgement.
/// </summary>
public static class DocumentsModule
{
    public const string Name = "Documents";
    public const string OwnerDeveloper = "Dev2";
}
