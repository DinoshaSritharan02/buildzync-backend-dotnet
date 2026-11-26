namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Muster verify receipt — present headcount only.</summary>
public sealed record AttendanceMusterVerifyReceiptDto(
    Guid ProjectId,
    DateOnly Date,
    int PresentCount,
    int RecordCount);
