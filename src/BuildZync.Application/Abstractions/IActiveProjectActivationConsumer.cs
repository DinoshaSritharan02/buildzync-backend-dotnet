using System.Globalization;
using System.Text.Json;

namespace BuildZync.Application.Abstractions;

/// <summary>
/// Versioned activation event contract published by Dev1 M3 Agreement activation outbox
/// and consumed idempotently by Dev2 Active Project module (M3-08 / BZSTD-57).
/// </summary>
public sealed record ProjectActivationEventContractV1(
    string EventId,
    int SchemaVersion,
    string ProjectId,
    string AgreementId,
    int AgreementVersion,
    string QuotationId,
    int QuotationVersion,
    DateTimeOffset OccurredAt)
{
    public const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static bool TryDeserialize(
        string? payloadJson,
        out ProjectActivationEventContractV1? contract,
        out string? error)
    {
        contract = null;
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            error = "Activation event payload JSON is missing.";
            return false;
        }

        ProjectActivationEventContractV1? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ProjectActivationEventContractV1>(payloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            error = $"Activation event payload JSON is malformed: {ex.Message}";
            return false;
        }

        if (parsed is null
            || parsed.SchemaVersion != SupportedSchemaVersion
            || string.IsNullOrWhiteSpace(parsed.EventId)
            || string.IsNullOrWhiteSpace(parsed.ProjectId)
            || string.IsNullOrWhiteSpace(parsed.AgreementId)
            || parsed.AgreementVersion < 1
            || string.IsNullOrWhiteSpace(parsed.QuotationId)
            || parsed.QuotationVersion < 1)
        {
            error = "Activation event payload violates v1 contract invariants.";
            return false;
        }

        contract = parsed;
        error = null;
        return true;
    }

    /// <summary>
    /// Deterministically maps canonical string project ID (<c>prj_32hex</c> or raw GUID)
    /// to the Active Project <see cref="Guid"/> identity.
    /// </summary>
    public static bool TryMapProjectGuid(string projectId, out Guid mappedGuid)
    {
        mappedGuid = Guid.Empty;
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return false;
        }

        var trimmed = projectId.Trim();
        if (Guid.TryParse(trimmed, out var direct))
        {
            mappedGuid = direct;
            return true;
        }

        if (trimmed.StartsWith("prj_", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(trimmed[4..], "N", out var stripped))
        {
            mappedGuid = stripped;
            return true;
        }

        return false;
    }
}

public sealed record ActivationConsumerDecision(bool Accepted, string? ErrorReason = null)
{
    public static ActivationConsumerDecision Ok() => new(true, null);

    public static ActivationConsumerDecision Reject(string reason) =>
        new(false, string.IsNullOrWhiteSpace(reason) ? "Consumer rejected activation event." : reason.Trim());
}

/// <summary>
/// Downstream idempotent consumer hook invoked once inside the activation consumption transaction
/// when Dev2 consumes a <see cref="ProjectActivationEventContractV1"/> event (M3-08).
/// </summary>
public interface IActiveProjectActivationConsumer
{
    Task<ActivationConsumerDecision> HandleProjectActivatedAsync(
        ProjectActivationEventContractV1 activationEvent,
        CancellationToken cancellationToken = default);
}
