namespace BuildZync.Application.Features.AiServices;

public interface IGeminiApiClient
{
    bool IsConfigured { get; }

    string ModelId { get; }

    Task<string?> GenerateContentAsync(
        string prompt,
        string? systemInstruction = null,
        string? audioBase64 = null,
        string? audioMimeType = null,
        CancellationToken cancellationToken = default);
}
