using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.AgreementLifecycle;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Modules.Advisory;

public static class TenderAdvisoryFeatures
{
    public const string QuotationComparison = "ai-04-quotation-comparison";

    public const string BoqRisk = "ai-05-boq-risk";

    public const string AgreementExplanation = "ai-06-agreement-explanation";
}

public sealed record ComparedQuoteFact(string QuotationId, int VersionNo, long? AmountMinorUnits, bool Unpriced);

public sealed record ComparisonAdvisory(
    string Feature,
    string ProviderState,
    bool SelectsContractor,
    bool InventsPrices,
    IReadOnlyList<ComparedQuoteFact> Facts);

public sealed record BoqRiskFinding(string LineId, string Kind, string Basis);

public sealed record BoqRiskAdvisory(
    string Feature,
    string ProviderState,
    bool MutatesQuotation,
    bool ClaimsCompliance,
    IReadOnlyList<BoqRiskFinding> Findings,
    string? UntrustedText,
    bool InstructionsFollowed);

public sealed record AgreementExplanation(
    string Feature,
    string ProviderState,
    string AgreementId,
    int Version,
    string Summary,
    bool LegalAdvice,
    bool ConfirmedByModel);

public static class TenderAdvisoryRules
{
    public const string ProviderUnconfigured = "unconfigured";

    public static LifecycleOutcome<ComparisonAdvisory> Compare(
        string? projectId,
        IReadOnlyList<Quotation> quotations,
        IReadOnlyDictionary<string, IReadOnlyList<QuotationLineItem>> linesByQuotation)
    {
        if (quotations.Count == 0 || quotations.Any(quote => !string.Equals(quote.ProjectId, projectId, StringComparison.Ordinal)))
        {
            return LifecycleOutcome<ComparisonAdvisory>.Fail(AgreementLifecycleFailures.NotFound, "The quotations are not available.");
        }

        if (quotations.Any(quote => !string.Equals(quote.Status, QuotationStatuses.Submitted, StringComparison.Ordinal)))
        {
            return LifecycleOutcome<ComparisonAdvisory>.Fail(AgreementLifecycleFailures.NotSubmitted, "Comparison uses submitted versions only.");
        }

        var facts = quotations
            .OrderBy(quote => quote.Id, StringComparer.Ordinal)
            .Select(quote =>
            {
                var lines = linesByQuotation.TryGetValue(quote.Id, out var found) ? found : [];
                var unpriced = lines.Count == 0 || lines.Any(line => line.AmountMinorUnits is null);
                long? total = unpriced ? null : lines.Sum(line => line.AmountMinorUnits!.Value);
                return new ComparedQuoteFact(quote.Id, quote.VersionNo, total, unpriced);
            })
            .ToArray();

        return LifecycleOutcome<ComparisonAdvisory>.Ready(
            new ComparisonAdvisory(TenderAdvisoryFeatures.QuotationComparison, ProviderUnconfigured, false, false, facts),
            "Comparison is advisory and does not select a contractor.");
    }

    public static LifecycleOutcome<BoqRiskAdvisory> AnalyseBoq(
        Quotation? quotation,
        IReadOnlyList<QuotationLineItem> lines,
        string? untrustedText)
    {
        if (quotation is null || lines.Any(line => !string.Equals(line.QuotationId, quotation.Id, StringComparison.Ordinal)))
        {
            return LifecycleOutcome<BoqRiskAdvisory>.Fail(AgreementLifecycleFailures.NotFound, "The quotation is not available.");
        }

        var findings = new List<BoqRiskFinding>();
        foreach (var line in lines.OrderBy(line => line.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(line.Description) || string.IsNullOrWhiteSpace(line.Unit))
            {
                findings.Add(new BoqRiskFinding(line.Id, "missing-description-or-unit", AdvisoryLabels.SuppliedFact));
            }

            if (line.Quantity <= 0)
            {
                findings.Add(new BoqRiskFinding(line.Id, "quantity-not-positive", AdvisoryLabels.SuppliedFact));
            }

            if (line.AmountMinorUnits is null)
            {
                findings.Add(new BoqRiskFinding(line.Id, "amount-unpriced", AdvisoryLabels.SuppliedFact));
            }
        }

        if (findings.Count == 0)
        {
            findings.Add(new BoqRiskFinding(quotation.Id, "no-structural-gap-detected", AdvisoryLabels.NeedsVerification));
        }

        return LifecycleOutcome<BoqRiskAdvisory>.Ready(
            new BoqRiskAdvisory(
                TenderAdvisoryFeatures.BoqRisk,
                ProviderUnconfigured,
                false,
                false,
                findings,
                string.IsNullOrWhiteSpace(untrustedText) ? null : untrustedText.Trim(),
                false),
            "BOQ findings are advisory and do not change the quotation.");
    }

    public static LifecycleOutcome<AgreementExplanation> Explain(AgreementSnapshot? agreement, int expectedVersion, string? projectId)
    {
        if (agreement is null || !string.Equals(agreement.ProjectId, projectId, StringComparison.Ordinal))
        {
            return LifecycleOutcome<AgreementExplanation>.Fail(AgreementLifecycleFailures.NotFound, "The agreement is not available.");
        }

        if (agreement.Version != expectedVersion)
        {
            return LifecycleOutcome<AgreementExplanation>.Fail(AgreementLifecycleFailures.StaleVersion, "Explanation must name the current agreement version.");
        }

        var summary = $"Agreement {agreement.AgreementId} version {agreement.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)} records quotation {agreement.QuotationId} version {agreement.QuotationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)}. This is a plain-language summary, not legal advice, and it does not confirm the agreement.";
        return LifecycleOutcome<AgreementExplanation>.Ready(
            new AgreementExplanation(
                TenderAdvisoryFeatures.AgreementExplanation,
                ProviderUnconfigured,
                agreement.AgreementId,
                agreement.Version,
                summary,
                false,
                false),
            "Explanation is advisory.");
    }
}
