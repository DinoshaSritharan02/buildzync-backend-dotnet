namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>DB v3.2 T87 <c>file_assets.access_class</c>.</summary>
public enum FileAccessClass
{
    OwnerPrivate = 0,
    ContractorPrivate = 1,
    SupervisorInternal = 2,
    OwnerPublished = 3,
    AdminGovernance = 4
}
