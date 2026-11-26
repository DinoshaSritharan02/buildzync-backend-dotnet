namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Append-only chat post (mutate prior rows forbidden — use revision separately).</summary>
public sealed record ChatPostMessageRequest(
    string BodyText,
    string? SourceLocale = null);
