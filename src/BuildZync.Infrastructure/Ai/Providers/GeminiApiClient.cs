using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BuildZync.Application.Features.AiServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BuildZync.Infrastructure.Ai.Providers;

public class GeminiOptions
{
    public const string SectionName = "BuildZync:Gemini";

    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } = "gemini-3.5-flash-lite";

    public string Endpoint { get; set; } = "https://generativelanguage.googleapis.com/v1beta";

    public int TimeoutSeconds { get; set; } = 30;

    public bool Enabled { get; set; } = true;
}

public class GeminiApiClient : IGeminiApiClient
{
    private readonly HttpClient _httpClient;
    private readonly GeminiOptions _options;
    private readonly ILogger<GeminiApiClient> _logger;

    public GeminiApiClient(
        HttpClient httpClient,
        IOptions<GeminiOptions> options,
        ILogger<GeminiApiClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        if (_options.TimeoutSeconds > 0)
        {
            _httpClient.Timeout = TimeSpan.FromSeconds(_options.TimeoutSeconds);
        }
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey) && _options.Enabled;

    public string ModelId => _options.Model;

    public async Task<string?> GenerateContentAsync(
        string prompt,
        string? systemInstruction = null,
        string? audioBase64 = null,
        string? audioMimeType = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            _logger.LogDebug("Gemini API key is not configured or disabled; proceeding with fallback provider.");
            return null;
        }

        try
        {
            var url = $"{_options.Endpoint.TrimEnd('/')}/models/{_options.Model}:generateContent";

            var parts = new List<object>();

            if (!string.IsNullOrWhiteSpace(audioBase64))
            {
                parts.Add(new
                {
                    inlineData = new
                    {
                        mimeType = string.IsNullOrWhiteSpace(audioMimeType) ? "audio/webm" : audioMimeType,
                        data = audioBase64
                    }
                });
            }

            parts.Add(new { text = prompt });

            object payload;
            if (!string.IsNullOrWhiteSpace(systemInstruction))
            {
                payload = new
                {
                    contents = new[]
                    {
                        new { parts }
                    },
                    systemInstruction = new
                    {
                        parts = new[]
                        {
                            new { text = systemInstruction }
                        }
                    },
                    generationConfig = new
                    {
                        temperature = 0.2
                    }
                };
            }
            else
            {
                payload = new
                {
                    contents = new[]
                    {
                        new { parts }
                    },
                    generationConfig = new
                    {
                        temperature = 0.2
                    }
                };
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Add("x-goog-api-key", _options.ApiKey);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning("Gemini API returned status code {StatusCode}: {ErrorBody}", response.StatusCode, errorBody);
                return null;
            }

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(responseJson);

            if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
                candidates.GetArrayLength() > 0 &&
                candidates[0].TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var respParts) &&
                respParts.GetArrayLength() > 0 &&
                respParts[0].TryGetProperty("text", out var textProp))
            {
                return textProp.GetString();
            }

            _logger.LogWarning("Gemini API returned response without text candidate: {ResponseJson}", responseJson);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to call Gemini API; falling back to deterministic local engine.");
            return null;
        }
    }
}
