using BuildZync.Contracts.Common;

namespace BuildZync.Contracts.Modules.ActiveProject;

/// <summary>
/// Provisional Active Project snapshot for Dev4/Dev6 typed fixtures (M0).
/// Field set is DESIGN_PROPOSED until the feature contract is frozen.
/// </summary>
public sealed record ActiveProjectSnapshotDto(
    Guid ProjectId,
    string Title,
    string District,
    string LifecycleStatus,
    Guid OrganisationId,
    Guid OwnerUserId,
    Guid ContractorPmUserId,
    Guid AssignedSupervisorUserId,
    MoneyAmountDto? ContractValue,
    int ReportedProgressPercent,
    int PublishedProgressPercent,
    int OwnerAcceptedProgressPercent,
    IReadOnlyList<ActiveMilestoneSummaryDto> Milestones);

public sealed record ActiveMilestoneSummaryDto(
    Guid MilestoneId,
    string Title,
    string Status,
    int SortOrder);
