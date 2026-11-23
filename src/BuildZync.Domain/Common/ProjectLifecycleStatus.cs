namespace BuildZync.Domain.Common;

/// <summary>
/// Conceptual project lifecycle labels for Active/Admin module design.
/// Final wire enums remain feature-frozen with Dev1 status contracts.
/// Invitation acceptance or quote selection must never imply <see cref="Active"/>.
/// </summary>
public enum ProjectLifecycleStatus
{
    Draft = 0,
    Tendering = 1,
    AgreementPending = 2,
    Active = 3,
    Handover = 4,
    Completed = 5
}
