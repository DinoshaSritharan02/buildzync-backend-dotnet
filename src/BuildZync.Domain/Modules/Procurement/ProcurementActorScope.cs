using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Procurement;

public static class ProcurementActorScope
{
    public static ProcurementResult<ActorContext> EnsureAssignedSupervisor(
        ActorContext actor,
        Guid projectId)
    {
        if (actor.Role != ActorRole.SiteSupervisor || !actor.IsAssignedTo(projectId))
        {
            return ProcurementResult<ActorContext>.Fail(
                ProcurementErrorCode.ActorNotInScope,
                "Assigned Site Supervisor required for material requests.");
        }

        return ProcurementResult<ActorContext>.Ok(actor);
    }

    public static ProcurementResult<ActorContext> EnsureAssignedPm(
        ActorContext actor,
        Guid projectId)
    {
        if (actor.Role != ActorRole.ContractorPm || !actor.IsAssignedTo(projectId))
        {
            return ProcurementResult<ActorContext>.Fail(
                ProcurementErrorCode.ActorNotInScope,
                "Assigned Contractor PM required for procurement approval / PO lifecycle.");
        }

        return ProcurementResult<ActorContext>.Ok(actor);
    }

    /// <summary>Suppliers are external records — no portal / login actor category.</summary>
    public static ProcurementResult<object> RejectSupplierLoginOrPortal(Guid? attemptedSupplierUserId = null) =>
        ProcurementResult<object>.Fail(
            ProcurementErrorCode.SupplierLoginDenied,
            attemptedSupplierUserId is Guid id
                ? $"Supplier login/portal denied for '{id}'. external_vendors are records only."
                : "Supplier login/portal denied. external_vendors are records only.");
}
