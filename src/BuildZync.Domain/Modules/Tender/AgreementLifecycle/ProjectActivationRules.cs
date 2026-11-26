using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Modules.Tender.AgreementLifecycle;

public static class ProjectActivationRules
{
    public const int EventSchemaVersion = 1;

    public static LifecycleOutcome<ActivationEventDraft> Evaluate(
        Project? project,
        AgreementSnapshot? agreement,
        Quotation? quotation,
        DateTimeOffset now)
    {
        if (project is null || agreement is null || !string.Equals(agreement.ProjectId, project.Id, StringComparison.Ordinal))
        {
            return LifecycleOutcome<ActivationEventDraft>.Fail(AgreementLifecycleFailures.NotFound, "The agreement is not available.");
        }

        if (string.Equals(project.Status, AgreementLifecyclePolicy.ActiveStatusLabel, StringComparison.Ordinal))
        {
            return LifecycleOutcome<ActivationEventDraft>.Fail(AgreementLifecycleFailures.AlreadyActive, "The project is already active.");
        }

        if (quotation is null
            || !string.Equals(quotation.Id, agreement.QuotationId, StringComparison.Ordinal)
            || quotation.VersionNo != agreement.QuotationVersion
            || !string.Equals(quotation.Status, QuotationStatuses.Submitted, StringComparison.Ordinal)
            || !string.Equals(quotation.ProjectId, project.Id, StringComparison.Ordinal))
        {
            return LifecycleOutcome<ActivationEventDraft>.Fail(AgreementLifecycleFailures.StaleVersion, "The selected quotation is no longer the submitted version.");
        }

        if (!agreement.BothConfirmedSameVersion)
        {
            return LifecycleOutcome<ActivationEventDraft>.Fail(AgreementLifecycleFailures.OneSided, "Both parties must confirm the same agreement version.");
        }

        return LifecycleOutcome<ActivationEventDraft>.Ready(
            new ActivationEventDraft(
                $"act_{project.Id}_v{agreement.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                EventSchemaVersion,
                project.Id,
                agreement.AgreementId,
                agreement.Version,
                agreement.QuotationId,
                agreement.QuotationVersion,
                now),
            "Activation is eligible. Persistence stays closed until the evidence policy and outbox are approved.");
    }
}

/// <summary>
/// Consumer contract for Dev2. Validation with Dev2 is still pending.
/// Private quotation lines, payment terms, and identity documents are not included.
/// </summary>
public static class ProjectActivationEventContract
{
    public static readonly string[] ConsumerFields =
    [
        "eventId",
        "schemaVersion",
        "projectId",
        "agreementId",
        "agreementVersion",
        "quotationId",
        "quotationVersion",
        "occurredAt"
    ];

    public static readonly string[] PrivateFields =
    [
        "boqLines",
        "paymentTerms",
        "legalName",
        "email",
        "phone",
        "documentBody"
    ];

    public const string Consumption = "Idempotent on eventId. A duplicate delivery must not create a second active project or a second WBS.";

    public const string Ordering = "Apply only the highest agreement version for the projectId. Ignore an event whose project is already active.";
}
