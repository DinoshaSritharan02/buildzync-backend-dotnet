using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Proves the acceptance clock date without opening a database connection.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M2ExpiryClockGuardTests
{
    [Fact]
    public void Fixed_clock_makes_the_expiry_date_eligible_and_the_previous_date_ineligible()
    {
        var asOf = M2AcceptanceClock.Date;
        Assert.Equal(new DateOnly(2026, 6, 15), asOf);
        Assert.Equal(12, M2AcceptanceClock.UtcNow.Hour);
        Assert.Equal(TimeSpan.Zero, M2AcceptanceClock.UtcNow.Offset);
        Assert.Equal(asOf, DateOnly.FromDateTime(M2AcceptanceClock.Instance.UtcNow.UtcDateTime));

        var onTheDate = Firm(asOf);
        var beforeTheDate = Firm(asOf.AddDays(-1));
        Assert.True(PrivateInvitationRules.IsEligible(onTheDate, asOf));
        Assert.False(PrivateInvitationRules.IsEligible(beforeTheDate, asOf));
    }

    private static Organisation Firm(DateOnly expiry) => new()
    {
        Id = "org_clock",
        OwnerPmUserId = "usr_clock",
        LegalName = "Clock",
        TradingName = "Clock",
        BusinessRegNo = "clock",
        CidaGrade = "C3",
        LocationSummary = "Colombo",
        HeadOfficeAddress = "Hidden",
        ServiceCategories = ["Residential"],
        ServiceDistricts = ["Colombo"],
        VerificationState = ContractorVerificationStates.Verified,
        VerificationExpiresAt = expiry,
        CreatedAt = M2AcceptanceClock.UtcNow
    };
}
