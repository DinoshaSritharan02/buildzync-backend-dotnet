namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Optimistic concurrency token for PM daily-report review/publish commands.</summary>
public sealed record DailyReportVersionedRequest(long ExpectedRowVersion);
