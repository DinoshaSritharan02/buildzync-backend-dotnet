using System.Security.Cryptography;
using System.Text;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Modules.Tender.AgreementLifecycle;

public static class AgreementConfirmationRules
{
    public static string Fingerprint(SelectedQuotation selection, long agreedSumMinorUnits)
    {
        var canonical = string.Join(
            '|',
            selection.ProjectId,
            selection.QuotationId,
            selection.VersionNo.ToString(System.Globalization.CultureInfo.InvariantCulture),
            selection.OrganisationId,
            agreedSumMinorUnits.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static LifecycleOutcome<AgreementSnapshot> Draft(
        SelectedQuotation selection,
        string agreementId,
        long agreedSumMinorUnits)
    {
        if (string.IsNullOrWhiteSpace(agreementId))
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.NotFound, "The agreement is not available.");
        }

        return LifecycleOutcome<AgreementSnapshot>.Ready(
            new AgreementSnapshot(
                agreementId,
                selection.ProjectId,
                selection.QuotationId,
                selection.VersionNo,
                selection.OrganisationId,
                selection.SelectedByUserId,
                Version: 1,
                Fingerprint(selection, agreedSumMinorUnits),
                OwnerConfirmed: false,
                OwnerConfirmedByUserId: null,
                OwnerConfirmedAt: null,
                ContractorConfirmed: false,
                ContractorConfirmedByUserId: null,
                ContractorConfirmedAt: null,
                RowVersion: 1),
            "Agreement draft recorded from the selected quotation.");
    }

    public static LifecycleOutcome<AgreementSnapshot> Confirm(
        InvitationActor actor,
        AgreementSnapshot? current,
        int expectedVersion,
        string? expectedFingerprint,
        long? expectedRowVersion,
        IReadOnlyList<OrganisationMembership> memberships,
        string? clientOrganisationId,
        DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(clientOrganisationId))
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(
                AgreementLifecycleFailures.ClientOrganisationRejected,
                "The organisation is taken from the agreement, not the client.");
        }

        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.Unauthenticated, "Authentication is required.");
        }

        if (current is null)
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.NotFound, "The agreement is not available.");
        }

        if (expectedRowVersion is not null && current.RowVersion != expectedRowVersion.Value)
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.StaleVersion, "The agreement changed before confirmation was stored.");
        }

        if (current.Version != expectedVersion || !string.Equals(current.Fingerprint, expectedFingerprint, StringComparison.Ordinal))
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.StaleVersion, "Confirmation must name the current agreement version.");
        }

        var ownerSide = string.Equals(actor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal)
            && string.Equals(actor.UserId, current.OwnerUserId, StringComparison.Ordinal);
        var contractorSide = string.Equals(actor.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal)
            && PrivateInvitationRules.ActivePmOrgIds(actor.UserId, memberships)
                .Contains(current.OrganisationId, StringComparer.Ordinal);

        if (!ownerSide && !contractorSide)
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.NotFound, "The agreement is not available.");
        }

        if (ownerSide && current.OwnerConfirmed && string.Equals(current.OwnerConfirmedByUserId, actor.UserId, StringComparison.Ordinal))
        {
            return LifecycleOutcome<AgreementSnapshot>.Ready(current, "Owner confirmation already recorded for this version.");
        }

        if (contractorSide && current.ContractorConfirmed && string.Equals(current.ContractorConfirmedByUserId, actor.UserId, StringComparison.Ordinal))
        {
            return LifecycleOutcome<AgreementSnapshot>.Ready(current, "Contractor confirmation already recorded for this version.");
        }

        if (ownerSide && current.OwnerConfirmed)
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.DuplicateSelection, "This agreement version already has an owner confirmation.");
        }

        if (contractorSide && current.ContractorConfirmed)
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.DuplicateSelection, "This agreement version already has a contractor confirmation.");
        }

        return LifecycleOutcome<AgreementSnapshot>.Ready(
            current with
            {
                OwnerConfirmed = ownerSide || current.OwnerConfirmed,
                OwnerConfirmedByUserId = ownerSide ? actor.UserId : current.OwnerConfirmedByUserId,
                OwnerConfirmedAt = ownerSide ? now : current.OwnerConfirmedAt,
                ContractorConfirmed = contractorSide || current.ContractorConfirmed,
                ContractorConfirmedByUserId = contractorSide ? actor.UserId : current.ContractorConfirmedByUserId,
                ContractorConfirmedAt = contractorSide ? now : current.ContractorConfirmedAt,
                RowVersion = current.RowVersion + 1
            },
            "Platform confirmation recorded. This is not a legal signature.");
    }

    public static LifecycleOutcome<AgreementSnapshot> Revise(
        InvitationActor actor,
        AgreementSnapshot? current,
        SelectedQuotation selection,
        long agreedSumMinorUnits,
        long? expectedRowVersion)
    {
        if (!actor.IsAuthenticated || !string.Equals(actor.UserId, current?.OwnerUserId, StringComparison.Ordinal))
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.NotFound, "The agreement is not available.");
        }

        if (current is null
            || !string.Equals(current.ProjectId, selection.ProjectId, StringComparison.Ordinal)
            || !string.Equals(current.QuotationId, selection.QuotationId, StringComparison.Ordinal))
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.NotFound, "The agreement is not available.");
        }

        if (expectedRowVersion is not null && current.RowVersion != expectedRowVersion.Value)
        {
            return LifecycleOutcome<AgreementSnapshot>.Fail(AgreementLifecycleFailures.StaleVersion, "The agreement changed before the revision was stored.");
        }

        return LifecycleOutcome<AgreementSnapshot>.Ready(
            current with
            {
                Version = current.Version + 1,
                Fingerprint = Fingerprint(selection, agreedSumMinorUnits),
                OwnerConfirmed = false,
                OwnerConfirmedByUserId = null,
                OwnerConfirmedAt = null,
                ContractorConfirmed = false,
                ContractorConfirmedByUserId = null,
                ContractorConfirmedAt = null,
                RowVersion = current.RowVersion + 1
            },
            "Agreement revision cleared earlier confirmations.");
    }
}
