namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Configure a Draft/Validated announcement payload before publish (M7-05).</summary>
public sealed record AdminAnnouncementConfigureRequest(
    string? Title = null,
    string? Body = null,
    string? Audience = null);
