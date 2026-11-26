namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Create a platform announcement draft (M7-05).</summary>
public sealed record AdminAnnouncementCreateRequest(
    string Title,
    string Body,
    string Audience = "AllEligibleUsers");
