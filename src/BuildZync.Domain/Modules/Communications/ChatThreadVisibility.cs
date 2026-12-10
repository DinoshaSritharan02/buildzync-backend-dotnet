namespace BuildZync.Domain.Modules.Communications;

/// <summary>DB v3.2 T79 <c>visibility</c>. InternalOnly never shared with Owner.</summary>
public enum ChatThreadVisibility
{
    OwnerAndPm = 0,
    InternalOnly = 1
}
