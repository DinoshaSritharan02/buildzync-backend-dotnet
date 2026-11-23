using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.Tests;

/// <summary>M6-09 — payment proof projections strip private slip keys.</summary>
public class PaymentProofProjectionPolicyTests
{
    private readonly PaymentProofProjectionPolicy _policy = new();

    [Fact]
    public void Projection_Omits_ObjectKey_And_Exposes_Proof_Vs_Receipt_State()
    {
        var pending = Sample(PmVerificationStatus.PendingPm, received: null);
        var dto = _policy.Project(pending);

        Assert.Equal("PendingPm", dto.PmVerificationStatus);
        Assert.Null(dto.AmountReceived);
        Assert.Equal("40000000", dto.AmountPaid.AmountMinorUnits);
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(PaymentProofSummaryDto)));
    }

    [Fact]
    public void Verified_Projection_Includes_Received_Amount()
    {
        var verified = Sample(PmVerificationStatus.VerifiedReceived, received: 400_000_00);
        var dto = _policy.Project(verified);

        Assert.Equal("VerifiedReceived", dto.PmVerificationStatus);
        Assert.Equal("40000000", dto.AmountReceived!.AmountMinorUnits);
    }

    private static ExternalPaymentRecord Sample(PmVerificationStatus status, long? received) =>
        new(
            Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd"),
            Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"),
            Guid.Parse("11111111-1111-4111-8111-111111111111"),
            "CBC-TXN-902188",
            PaymentMethod.BankTransfer,
            "Commercial Bank",
            400_000_00,
            new DateOnly(2026, 11, 18),
            "org/proj/slips/private.pdf",
            Guid.NewGuid(),
            status,
            status == PmVerificationStatus.VerifiedReceived ? Guid.NewGuid() : null,
            status == PmVerificationStatus.VerifiedReceived
                ? DateTimeOffset.Parse("2026-11-19T15:00:00Z")
                : null,
            received,
            ReconciledAt: null,
            Notes: null,
            DateTimeOffset.Parse("2026-11-19T12:00:00Z"));
}
