namespace BuildZync.Contracts.Modules.Communications;

/// <summary>Append-only chat revision — prior message body stays immutable.</summary>
public sealed record ChatReviseMessageRequest(
    string BodyText,
    string? SourceLocale = null);
