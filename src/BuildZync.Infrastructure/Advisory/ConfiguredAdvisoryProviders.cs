using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BuildZync.Infrastructure.Advisory;

/// <summary>
/// Configuration-backed OpenAI-compatible HTTP advisory model provider.
/// Fails closed with Unavailable when BuildZync:Ai:Endpoint and ApiKey are not configured.
/// </summary>
public sealed class ConfiguredHttpAdvisoryModelProvider(
    IConfiguration configuration,
    HttpClient? httpClient = null) : IAdvisoryModelProvider
{
    private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        AllowAutoRedirect = false
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    public string ProviderId => configuration["BuildZync:Ai:ProviderId"] ?? "configured-http";

    public async Task<AdvisoryProviderResult> CompleteAsync(string featureCode, CancellationToken cancellationToken)
    {
        var endpoint = configuration["BuildZync:Ai:Endpoint"]?.Trim();
        var apiKey = configuration["BuildZync:Ai:ApiKey"]?.Trim();
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(apiKey))
        {
            return AdvisoryProviderResult.Unavailable();
        }

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return new AdvisoryProviderResult(AdvisoryProviderStatus.Failed, null);
        }

        var model = configuration["BuildZync:Ai:Model"] ?? "gpt-4o-mini";
        var client = httpClient ?? SharedHttpClient;

        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        var payload = new
        {
            model,
            messages = new[]
            {
                new { role = "system", content = $"You are BuildZync advisory helper for {featureCode}. Return concise JSON." },
                new { role = "user", content = $"Provide grounded advisory narrative for feature {featureCode}." }
            },
            temperature = 0.2
        };
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new AdvisoryProviderResult(AdvisoryProviderStatus.Failed, null);
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("choices", out var choices)
                && choices.ValueKind == JsonValueKind.Array
                && choices.GetArrayLength() > 0)
            {
                var content = choices[0].GetProperty("message").GetProperty("content").GetString();
                if (!string.IsNullOrWhiteSpace(content))
                {
                    var wrapped = JsonSerializer.Serialize(new
                    {
                        schema = AdvisoryNarrative.Schema,
                        narrative = content.Trim()
                    });
                    return new AdvisoryProviderResult(AdvisoryProviderStatus.Completed, wrapped);
                }
            }

            return new AdvisoryProviderResult(AdvisoryProviderStatus.Malformed, null);
        }
        catch (TaskCanceledException)
        {
            return new AdvisoryProviderResult(AdvisoryProviderStatus.TimedOut, null);
        }
        catch (HttpRequestException)
        {
            return new AdvisoryProviderResult(AdvisoryProviderStatus.Failed, null);
        }
    }
}

/// <summary>
/// Strictly org-scoped retriever reading persisted company knowledge docs from PostgreSQL.
/// Never queries or returns records belonging to another organisation.
/// </summary>
public sealed class EfVaultChunkRetriever(BuildZyncDbContext dbContext) : IVaultChunkRetriever
{
    public string Mode => "postgres-org-scoped";

    public async Task<VaultRetrievalBatch> RetrieveAsync(
        VaultRetrievalScope scope,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(scope.OrgId) || string.IsNullOrWhiteSpace(scope.VaultId))
        {
            return new VaultRetrievalBatch(scope.OrgId ?? string.Empty, [], Mode);
        }

        var query = dbContext.Set<CompanyAiKnowledgeDoc>()
            .AsNoTracking()
            .Where(doc => doc.OrgId == scope.OrgId
                && doc.VaultId == scope.VaultId
                && doc.Status == VaultDocumentStates.Indexed);

        if (scope.DocumentIds is not null)
        {
            if (scope.DocumentIds.Count == 0)
            {
                return new VaultRetrievalBatch(scope.OrgId, [], Mode);
            }

            .Where(doc => doc.OrgId == scope.OrgId && doc.VaultId == scope.VaultId);

        if (scope.DocumentIds is { Count: > 0 })
        {
            query = query.Where(doc => scope.DocumentIds.Contains(doc.Id));
        }

        var docs = await query
            .OrderByDescending(doc => doc.CreatedAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        var evidence = docs
            .Select((doc, idx) => new VaultChunkEvidence(
                $"chk_{doc.Id}_{idx + 1}",
                doc.Id,
                doc.VaultId,
                doc.OrgId,
                idx,
                $"{doc.DocumentTitle} ({doc.DocType})",
                CompanyVaultRules.VersionOf(doc)))
                doc.Status))
            .ToArray();

        return new VaultRetrievalBatch(scope.OrgId, evidence, Mode);
    }
}
