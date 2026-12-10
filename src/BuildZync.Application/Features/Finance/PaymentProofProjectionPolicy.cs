using System.Reflection;
using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.Features.Finance;

/// <summary>
/// M6-09 payment proof projections — strips private slip object keys; surfaces proof vs receipt state.
/// </summary>
public sealed class PaymentProofProjectionPolicy
{
    public PaymentProofSummaryDto Project(ExternalPaymentRecord record) =>
        new(
            record.Id,
            record.ClaimId,
            record.ProjectId,
            record.PaymentRef,
            record.PaymentMethod.ToString(),
            record.BankName,
            MoneyAmountDto.Lkr(record.AmountPaidMinorUnits),
            record.ReceivedAmountMinorUnits is long received
                ? MoneyAmountDto.Lkr(received)
                : null,
            record.PmVerificationStatus.ToString(),
            record.PaymentDate,
            record.VerifiedAt,
            record.ReconciledAt);

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type dtoType)
    {
        var leaks = new List<string>();
        foreach (var property in dtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksLikePrivate(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksLikePrivate(string name) =>
        name.Contains("ObjectKey", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("SlipImageUrl", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("FileAsset", StringComparison.OrdinalIgnoreCase);
}
