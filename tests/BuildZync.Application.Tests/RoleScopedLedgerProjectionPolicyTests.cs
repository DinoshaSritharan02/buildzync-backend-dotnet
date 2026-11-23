using BuildZync.Application.Features.FieldOperations;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.Tests;

/// <summary>M6-04 — PM / Supervisor / Owner / Admin ledger projections + private field leakage.</summary>
public class RoleScopedLedgerProjectionPolicyTests
{
    private readonly RoleScopedLedgerProjectionPolicy _policy = new();

    private static ProjectDayLedger SampleLedger() =>
        new(
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.OrganisationId,
            new DateOnly(2026, 11, 19),
            PresentHeadcount: 1,
            TotalHoursWorked: 8m,
            LabourAccrualMinorUnits: 800_000,
            MachineryAccrualMinorUnits: 250_000,
            GrandTotalMinorUnits: 1_050_000,
            WorkforceLines:
            [
                new WorkforceLedgerLine(
                    Guid.Parse("55555555-5555-4555-8555-555555555555"),
                    "Kamal Perera",
                    "Mason",
                    8m,
                    true,
                    800_000,
                    800_000)
            ],
            MachineryLines:
            [
                new MachineryLedgerLine(
                    Guid.Parse("77777777-7777-4777-8777-777777777777"),
                    "Excavator 20T",
                    1,
                    250_000,
                    250_000)
            ]);

    [Fact]
    public void Pm_Projection_Includes_Private_Wages_And_Rates()
    {
        var dto = _policy.ProjectForPm(ActiveProjectSyntheticFixture.ContractorPm(), SampleLedger());

        Assert.Equal(800_000, dto.LabourAccrualMinorUnits);
        Assert.Equal(250_000, dto.MachineryAccrualMinorUnits);
        Assert.Equal(800_000, dto.WorkforceLines[0].DailyWageMinorUnits);
        Assert.Equal(250_000, dto.MachineryLines[0].DailyRateMinorUnits);
    }

    [Fact]
    public void Supervisor_Projection_Omits_Wages_Rates_And_Accruals()
    {
        var dto = _policy.ProjectForSupervisor(
            ActiveProjectSyntheticFixture.AssignedSupervisor(),
            SampleLedger());

        Assert.Equal(1, dto.PresentHeadcount);
        Assert.Equal(8m, dto.TotalHoursWorked);
        Assert.Equal("Kamal Perera", dto.WorkforceLines[0].FullName);
        Assert.Equal("Excavator 20T", dto.MachineryLines[0].EquipmentType);

        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(SupervisorDayLedgerDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(SupervisorWorkforceLedgerLineDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(SupervisorMachineryLedgerLineDto)));
    }

    [Fact]
    public void Owner_Projection_Is_Published_Only_Without_Private_Fields()
    {
        var published = _policy.ProjectForOwner(
            ActiveProjectSyntheticFixture.Owner(),
            SampleLedger(),
            publishedToOwner: true,
            publishedAt: DateTimeOffset.Parse("2026-11-19T18:00:00Z"));

        Assert.NotNull(published);
        Assert.Equal(1, published!.PresentHeadcount);
        Assert.Equal(8m, published.TotalHoursWorked);

        var unpublished = _policy.ProjectForOwner(
            ActiveProjectSyntheticFixture.Owner(),
            SampleLedger(),
            publishedToOwner: false,
            publishedAt: null);
        Assert.Null(unpublished);

        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerDayLedgerSummaryDto)));
    }

    [Fact]
    public void Admin_Projection_Is_Metadata_Only_Without_Commercial_Amounts()
    {
        var dto = _policy.ProjectForAdmin(
            ActiveProjectSyntheticFixture.PlatformAdminWithMfa(),
            SampleLedger());

        Assert.Equal(1, dto.WorkforceLineCount);
        Assert.Equal(1, dto.PresentHeadcount);
        Assert.Equal(1, dto.MachineryLineCount);

        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(AdminDayLedgerMetadataDto)));
    }

    [Fact]
    public void Pm_Dto_Is_Allowed_To_Carry_Private_Fields_By_Design()
    {
        var leaks = _policy.DetectPrivateFieldLeakage(typeof(PmDayLedgerDto));
        Assert.Contains(leaks, name => name.Contains("Wage", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Accrual", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(leaks, name => name.Contains("Rate", StringComparison.OrdinalIgnoreCase)
            || name.Contains("GrandTotal", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Unassigned_Actor_Cannot_Project_Ledger()
    {
        var outsider = new ActorContext(
            Guid.NewGuid(),
            ActorRole.ContractorPm,
            SyntheticFixtureIds.OrganisationId,
            AssignedProjectIds: [],
            MfaVerified: false);

        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectForPm(outsider, SampleLedger()));
    }
}
