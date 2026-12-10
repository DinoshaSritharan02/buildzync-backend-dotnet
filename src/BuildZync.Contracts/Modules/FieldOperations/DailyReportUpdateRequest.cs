namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Supervisor updates a Draft daily report before submit.</summary>
public sealed record DailyReportUpdateRequest(
    string SummaryOfWork,
    int LabourHeadcount,
    string? WeatherCondition = null,
    string? MachineryOnSite = null,
    string? DeliveriesReceived = null,
    string? DelaysOrStoppages = null,
    string? SafetyIncidents = null);
