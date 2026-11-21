namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>
/// Workforce, attendance, daily reports and site evidence (M5) + day ledger (M6-04).
/// M5-01: <see cref="DailySiteReportService"/> / <see cref="AttendanceService"/> (Auth-independent; workers have no login).
/// M5-02: <see cref="Media.EvidenceMediaService"/> / <see cref="Media.PrivateObjectAccessPolicy"/>.
/// M5-03: <see cref="DailyReportReviewService"/> (Reviewed ≠ Published; version conflict).
/// M6-04: <see cref="WorkforceLedgerService"/> — private labour rates / machinery hire; role-scoped projections strip wages for non-PM.
/// </summary>
public static class FieldOperationsModule
{
    public const string Name = "FieldOperations";
    public const string OwnerDeveloper = "Dev2";
}
