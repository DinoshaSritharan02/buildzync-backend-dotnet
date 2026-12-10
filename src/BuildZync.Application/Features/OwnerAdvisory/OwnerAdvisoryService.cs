using System.Text.Json;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Features.OwnerAdvisory;

public interface IOwnerAdvisoryStore
{
    Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Organisation>> ListOrganisationsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovedPriceReference>> ListApprovedPriceReferencesAsync(CancellationToken cancellationToken);
}

public enum AdvisoryProviderStatus
{
    Unavailable,
    Completed,
    Failed,
    TimedOut,
    Malformed
}

public sealed record AdvisoryProviderResult(AdvisoryProviderStatus Status, string? StructuredJson)
{
    public static AdvisoryProviderResult Unavailable() => new(AdvisoryProviderStatus.Unavailable, null);
}

public interface IAdvisoryModelProvider
{
    string ProviderId { get; }

    Task<AdvisoryProviderResult> CompleteAsync(string featureCode, CancellationToken cancellationToken);

    Task<AdvisoryProviderResult> CompleteAsync(
        string featureCode,
        string? promptContext,
        CancellationToken cancellationToken) =>
        CompleteAsync(featureCode, cancellationToken);
}

public sealed class UnconfiguredAdvisoryModelProvider : IAdvisoryModelProvider
{
    public string ProviderId => "unconfigured";

    public Task<AdvisoryProviderResult> CompleteAsync(string featureCode, CancellationToken cancellationToken) =>
        Task.FromResult(AdvisoryProviderResult.Unavailable());
}

public sealed class OwnerAdvisoryService(IOwnerAdvisoryStore store, IAdvisoryModelProvider provider, IInvitationClock clock)
{
    public async Task<MatchOutcome> MatchAsync(
        ActorContext? actor,
        MatchInput input,
        AiQuotaSnapshot? quota,
        CancellationToken cancellationToken)
    {
        var decision = AdvisorySafety.EvaluateQuota(quota);
        if (decision.State == AdvisoryLabels.QuotaExceeded)
        {
            return MatchOutcome.Fail(AdvisoryFailures.QuotaExceeded, "The approved advisory quota is exhausted.");
        }

        var invitationActor = ToActor(actor);
        if (!AdvisorySafety.AuthorizeOwner(invitationActor, input.ClientOwnerUserId, out var failure, out var message))
        {
            return MatchOutcome.Fail(failure!, message!);
        }

        if (!string.IsNullOrWhiteSpace(input.ClientOrganisationId))
        {
            return MatchOutcome.Fail(AdvisoryFailures.ClientOrganisationRejected, "Organisation selection is not taken from the client.");
        }

        Project? project = null;
        if (!string.IsNullOrWhiteSpace(input.ProjectId))
        {
            project = await store.FindProjectAsync(input.ProjectId, cancellationToken);
            if (project is null || !string.Equals(project.OwnerUserId, invitationActor.UserId, StringComparison.Ordinal))
            {
                return MatchOutcome.Fail(AdvisoryFailures.NotOwner, "The project is not available.");
            }
        }

        var organisations = await store.ListOrganisationsAsync(cancellationToken);
        var matched = ContractorMatchRules.Match(
            invitationActor,
            project,
            input,
            organisations,
            DateOnly.FromDateTime(clock.UtcNow.UtcDateTime),
            decision);
        return await FinishAsync(matched, matched.Disposition, AdvisoryFeatures.MatchContractors, decision, cancellationToken, matched.WithDisposition);
    }

    public async Task<ScopeDraftOutcome> DraftScopeAsync(
        ActorContext? actor,
        ScopeDraftInput input,
        AiQuotaSnapshot? quota,
        CancellationToken cancellationToken)
    {
        var decision = AdvisorySafety.EvaluateQuota(quota);
        if (decision.State == AdvisoryLabels.QuotaExceeded)
        {
            return ScopeDraftOutcome.Fail(AdvisoryFailures.QuotaExceeded, "The approved advisory quota is exhausted.");
        }

        var invitationActor = ToActor(actor);
        if (!AdvisorySafety.AuthorizeOwner(invitationActor, input.ClientOwnerUserId, out var failure, out var message))
        {
            return ScopeDraftOutcome.Fail(failure!, message!);
        }

        Project? project = null;
        if (!string.IsNullOrWhiteSpace(input.ProjectId))
        {
            project = await store.FindProjectAsync(input.ProjectId, cancellationToken);
            if (project is null || !string.Equals(project.OwnerUserId, invitationActor.UserId, StringComparison.Ordinal))
            {
                return ScopeDraftOutcome.Fail(AdvisoryFailures.NotOwner, "The project is not available.");
            }
        }

        var drafted = ScopeDraftRules.Draft(invitationActor, project, input, decision);
        return await FinishAsync(drafted, drafted.Disposition, AdvisoryFeatures.ScopeDraft, decision, cancellationToken, drafted.WithDisposition);
    }

    public async Task<BudgetSanityOutcome> ReviewBudgetAsync(
        ActorContext? actor,
        BudgetSanityInput input,
        AiQuotaSnapshot? quota,
        CancellationToken cancellationToken)
    {
        var decision = AdvisorySafety.EvaluateQuota(quota);
        if (decision.State == AdvisoryLabels.QuotaExceeded)
        {
            return BudgetSanityOutcome.Fail(AdvisoryFailures.QuotaExceeded, "The approved advisory quota is exhausted.");
        }

        var invitationActor = ToActor(actor);
        if (!AdvisorySafety.AuthorizeOwner(invitationActor, input.ClientOwnerUserId, out var failure, out var message))
        {
            return BudgetSanityOutcome.Fail(failure!, message!);
        }

        Project? project = null;
        if (!string.IsNullOrWhiteSpace(input.ProjectId))
        {
            project = await store.FindProjectAsync(input.ProjectId, cancellationToken);
            if (project is null || !string.Equals(project.OwnerUserId, invitationActor.UserId, StringComparison.Ordinal))
            {
                return BudgetSanityOutcome.Fail(AdvisoryFailures.NotOwner, "The project is not available.");
            }
        }

        var references = await store.ListApprovedPriceReferencesAsync(cancellationToken);
        var reviewed = BudgetSanityRules.Review(invitationActor, project, input, references, decision);
        return await FinishAsync(reviewed, reviewed.Disposition, AdvisoryFeatures.BudgetSanity, decision, cancellationToken, reviewed.WithDisposition);
    }

    private async Task<T> FinishAsync<T>(
        T outcome,
        AdvisoryDisposition? disposition,
        string featureCode,
        AiQuotaDecision quota,
        CancellationToken cancellationToken,
        Func<AdvisoryDisposition, T> apply)
        where T : class
    {
        if (disposition is null || quota.BlocksProvider)
        {
            return outcome;
        }

        var providerResult = await ReadProviderAsync(featureCode, cancellationToken);
        if (providerResult.Failure is not null)
        {
            return featureCode switch
            {
                AdvisoryFeatures.MatchContractors => (T)(object)MatchOutcome.Fail(providerResult.Failure, "The advisory provider could not be used."),
                AdvisoryFeatures.ScopeDraft => (T)(object)ScopeDraftOutcome.Fail(providerResult.Failure, "The advisory provider could not be used."),
                _ => (T)(object)BudgetSanityOutcome.Fail(providerResult.Failure, "The advisory provider could not be used.")
            };
        }

        return apply(disposition.WithProvider(providerResult.State, providerResult.Narrative));
    }

    private async Task<(string State, string? Narrative, string? Failure)> ReadProviderAsync(
        string featureCode,
        CancellationToken cancellationToken)
    {
        AdvisoryProviderResult result;
        try
        {
            result = await provider.CompleteAsync(featureCode, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return ("failed", null, AdvisoryFailures.ProviderFailed);
        }

        if (result.Status == AdvisoryProviderStatus.Unavailable)
        {
            return ("unconfigured", null, null);
        }

        if (result.Status == AdvisoryProviderStatus.Failed)
        {
            return ("failed", null, AdvisoryFailures.ProviderFailed);
        }

        if (result.Status == AdvisoryProviderStatus.TimedOut)
        {
            return ("timed-out", null, AdvisoryFailures.ProviderTimeout);
        }

        if (result.Status == AdvisoryProviderStatus.Completed && AdvisoryNarrative.TryRead(result.StructuredJson, out var narrative))
        {
            return ("completed", narrative, null);
        }

        return ("malformed", null, AdvisoryFailures.MalformedOutput);
    }

    private static InvitationActor ToActor(ActorContext? actor) =>
        actor is null
            ? new InvitationActor(null, null, false)
            : new InvitationActor(actor.UserId, MapCategory(actor.Role), true);

    private static string MapCategory(ActorRole role) => role switch
    {
        ActorRole.Owner => AccountCategories.ProjectOwner,
        ActorRole.ContractorPm => AccountCategories.ContractorPm,
        ActorRole.SiteSupervisor => AccountCategories.SiteSupervisor,
        ActorRole.PlatformAdmin => AccountCategories.PlatformAdmin,
        _ => "Unknown"
    };
}

public static class AdvisoryNarrative
{
    public const string Schema = "buildzync.advisory.narrative.v1";

    public static bool TryRead(string? json, out string? narrative)
    {
        narrative = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name is not ("schema" or "narrative"))
                {
                    return false;
                }
            }

            if (!document.RootElement.TryGetProperty("schema", out var schema)
                || schema.GetString() != Schema
                || !document.RootElement.TryGetProperty("narrative", out var text)
                || text.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            narrative = text.GetString();
            return narrative is { Length: > 0 and <= 2000 };
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
