using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.AgreementLifecycle;

namespace BuildZync.Application.Features.AgreementLifecycle;

/// <summary>
/// Decides activation eligibility and refuses to persist it.
/// Legal signature, the outbox table, and a live PostgreSQL transaction are not approved.
/// </summary>
public sealed class AgreementLifecycleService
{
    public LifecycleOutcome<ActivationEventDraft> DecideActivation(
        Project? project,
        AgreementSnapshot? agreement,
        Quotation? quotation,
        DateTimeOffset now)
    {
        var decision = ProjectActivationRules.Evaluate(project, agreement, quotation, now);
        if (!decision.Succeeded)
        {
            return decision;
        }

        _ = AgreementLifecyclePolicy.ActivationReleaseApproved;
        _ = AgreementLifecyclePolicy.OutboxPersistenceApproved;
        return LifecycleOutcome<ActivationEventDraft>.Fail(
            AgreementLifecycleFailures.ActivationBlocked,
            "Activation is eligible in memory and is not persisted. Evidence policy and the outbox table are not approved.");
    }
}
