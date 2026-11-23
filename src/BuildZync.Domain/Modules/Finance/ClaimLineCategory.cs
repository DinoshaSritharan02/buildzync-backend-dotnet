namespace BuildZync.Domain.Modules.Finance;

/// <summary>DB v3.2 T73 <c>claim_line_items.category</c>.</summary>
public enum ClaimLineCategory
{
    Base = 0,
    Variation = 1,
    Unforeseen = 2,
    Advance = 3,
    Salary = 4
}
