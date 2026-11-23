namespace BuildZync.Domain.Modules.Finance;

/// <summary>DB v3.2 T73 <c>claim_line_items.source_type</c>.</summary>
public enum ClaimLineSourceType
{
    Milestone = 0,
    MaterialRequest = 1,
    WorkforceAttendance = 2,
    Variation = 3,
    Unforeseen = 4
}
