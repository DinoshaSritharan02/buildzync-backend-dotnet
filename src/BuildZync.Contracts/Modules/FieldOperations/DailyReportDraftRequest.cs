namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Supervisor creates a daily report draft (does not submit).</summary>
public sealed record DailyReportDraftRequest(
    DateOnly ReportDate,
    string WeatherCondition);
