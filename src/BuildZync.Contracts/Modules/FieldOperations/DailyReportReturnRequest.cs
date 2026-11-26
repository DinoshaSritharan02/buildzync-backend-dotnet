namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>PM return-to-supervisor command (reason mandatory).</summary>
public sealed record DailyReportReturnRequest(
    long ExpectedRowVersion,
    string ReturnReason);
