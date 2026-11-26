using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Modules.Advisory;

public static class BoqDraftRules
{
    public const string SchemaVersion = "buildzync.internal.ai-08.v1";

    public static BoqDraftOutcome Draft(
        string orgId,
        Project? project,
        TenderInvitation? invitation,
        VaultQueryOutcome? evidence,
        BoqDraftInput input,
        AiQuotaDecision quota)
    {
        if (!string.IsNullOrWhiteSpace(input.ClientInvitationId))
        {
            return BoqDraftOutcome.Fail(
                VaultFailures.ClientInvitationRejected,
                "The invitation is taken from the stored tender.");
        }

        if (!string.IsNullOrWhiteSpace(input.ClientDrawingUrl))
        {
            return BoqDraftOutcome.Fail(VaultFailures.InvalidInput, "Drawing retrieval is not configured.");
        }

        if (project is null
            || invitation is null
            || !string.Equals(invitation.ProjectId, project.Id, StringComparison.Ordinal)
            || !string.Equals(invitation.OrgId, orgId, StringComparison.Ordinal)
            || !string.Equals(project.Id, input.ProjectId, StringComparison.Ordinal))
        {
            return BoqDraftOutcome.Fail(VaultFailures.NotAvailable, "The tender is not available.");
        }

        decimal? quantity = null;
        if (input.QuantityWire is not null)
        {
            if (!QuotationRules.TryDraftQuantity(input.QuantityWire, out var parsedQuantity))
            {
                return BoqDraftOutcome.Fail(VaultFailures.InvalidQuantity, "The BOQ quantity is not valid.");
            }

            quantity = parsedQuantity;
        }

        long? rate = null;
        if (input.RateWire is not null)
        {
            if (!LkrMinorUnits.TryParseNonNegativeWire(input.RateWire, out var parsedRate, out _))
            {
                return BoqDraftOutcome.Fail(VaultFailures.InvalidMoney, "The rate is not a valid non-negative LKR minor-unit value.");
            }

            rate = parsedRate.Value;
        }

        if (!AdvisorySafety.TryOwnerText(input.Assumptions, out var assumptions, out _))
        {
            return BoqDraftOutcome.Fail(VaultFailures.InvalidInput, "The assumption text is not valid.");
        }

        var citations = evidence?.Succeeded == true ? evidence.Citations ?? [] : [];
        var hasEvidence = citations.Count > 0;
        var limitations = new List<string>
        {
            "This BOQ is an editable suggestion. It was not saved or submitted.",
            "No rate was multiplied by quantity. No tax, margin, or rounding was applied.",
            "Company vault text was not copied into a price."
        };
        if (!hasEvidence)
        {
            limitations.Add("No structured company rate evidence was available. No price was fabricated.");
        }

        if (quota.State == AdvisoryLabels.QuotaUnset)
        {
            limitations.Add("Usage quota policy is unset. Vault token and request defaults were not applied.");
        }

        var line = new BoqSuggestionLine(
            AdvisoryLabels.Suggestion,
            project.ProjectType,
            string.IsNullOrWhiteSpace(assumptions) ? "No work item was supplied." : assumptions,
            null,
            quantity,
            rate,
            null,
            assumptions,
            hasEvidence
                ? "A company citation is attached. The PM must enter any rate explicitly."
                : "No structured quantity or company rate was supplied.",
            citations);

        return BoqDraftOutcome.Ready(
            AdvisoryDisposition.Ephemeral(SchemaVersion, quota),
            new BoqDraftHeader(project.Id, invitation.Id, orgId, project.ProjectType, project.District, invitation.TenderTitle),
            [line],
            limitations);
    }
}
