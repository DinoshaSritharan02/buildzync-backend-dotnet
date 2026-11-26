using System.Globalization;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Modules.Tender.Quotations;

public static class QuotationRules
{
    public static QuotationOutcome AuthorizePm(InvitationActor actor)
    {
        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return QuotationOutcome.Fail(QuotationFailures.Unauthenticated, "Authentication is required.");
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            return QuotationOutcome.Fail(QuotationFailures.WrongRole, "This action is limited to the contractor PM.");
        }

        return QuotationOutcome.Versions([]);
    }

    public static QuotationOutcome Create(
        InvitationActor actor,
        TenderInvitation? invitation,
        IReadOnlyList<OrganisationMembership> memberships,
        IReadOnlyList<Quotation> existing,
        QuotationDraftInput input,
        IQuotationIdGenerator ids,
        DateTimeOffset now)
    {
        var gate = Authorize(actor, invitation, memberships, input.ClientOrganisationId, input.ClientProjectId);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (invitation!.Status is not (InvitationStatuses.Invited or "Accepted"))
        {
            return QuotationOutcome.Fail(QuotationFailures.InvalidTransition, "A quotation cannot be prepared for this invitation.");
        }

        if (existing.Any(quotation => string.Equals(quotation.TenderInvitationId, invitation.Id, StringComparison.Ordinal)))
        {
            return QuotationOutcome.Fail(QuotationFailures.DraftOpen, "This invitation already has a quotation version.");
        }

        var built = BuildLines(input, ids, quotationId: null);
        if (!built.Succeeded)
        {
            return built.Outcome;
        }

        var quotation = NewHeader(actor, invitation, input, ids, now, version: 1, supersedes: null, built.Lines, built.Total);
        foreach (var line in built.Lines)
        {
            line.QuotationId = quotation.Id;
        }

        return QuotationOutcome.Ready(quotation, built.Lines);
    }

    public static QuotationOutcome ReplaceDraft(
        InvitationActor actor,
        TenderInvitation? invitation,
        Quotation? quotation,
        IReadOnlyList<OrganisationMembership> memberships,
        QuotationDraftInput input,
        long expectedRowVersion,
        IQuotationIdGenerator ids,
        DateTimeOffset now)
    {
        var gate = Authorize(actor, invitation, memberships, input.ClientOrganisationId, input.ClientProjectId);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var owned = RequireOwnDraft(quotation, invitation!, expectedRowVersion);
        if (!owned.Succeeded)
        {
            return owned;
        }

        var built = BuildLines(input, ids, quotation!.Id);
        if (!built.Succeeded)
        {
            return built.Outcome;
        }

        var updated = Copy(quotation);
        updated.ProposedDurationMonths = input.ProposedDurationMonths!.Value;
        updated.PaymentTermsText = input.PaymentTermsText!.Trim();
        updated.ValidityDays = input.ValidityDays!.Value;
        updated.ProposedStartDate = input.ProposedStartDate!.Value;
        updated.EstimatedCompletionDate = input.EstimatedCompletionDate!.Value;
        updated.TotalBidMinorUnits = built.Total;
        updated.UpdatedAt = now;
        updated.RowVersion = RecordVersion.RequireNext(quotation.RowVersion);
        return QuotationOutcome.Ready(updated, built.Lines);
    }

    public static QuotationOutcome Submit(
        InvitationActor actor,
        TenderInvitation? invitation,
        Quotation? quotation,
        IReadOnlyList<OrganisationMembership> memberships,
        string? clientOrganisationId,
        long expectedRowVersion,
        DateTimeOffset now)
    {
        var gate = Authorize(actor, invitation, memberships, clientOrganisationId, clientProjectId: null);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var owned = RequireOwnDraft(quotation, invitation!, expectedRowVersion);
        if (!owned.Succeeded)
        {
            return owned;
        }

        var submitted = Copy(quotation!);
        submitted.Status = QuotationStatuses.Submitted;
        submitted.SubmittedAt = now;
        submitted.SubmittedByUserId = actor.UserId!;
        submitted.UpdatedAt = now;
        submitted.RowVersion = RecordVersion.RequireNext(quotation!.RowVersion);
        return QuotationOutcome.Ready(submitted, []);
    }

    public static QuotationOutcome Revise(
        InvitationActor actor,
        TenderInvitation? invitation,
        Quotation? basedOn,
        IReadOnlyList<QuotationLineItem> basedLines,
        IReadOnlyList<Quotation> existing,
        IReadOnlyList<OrganisationMembership> memberships,
        string? clientOrganisationId,
        IQuotationIdGenerator ids,
        DateTimeOffset now)
    {
        var gate = Authorize(actor, invitation, memberships, clientOrganisationId, clientProjectId: null);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (basedOn is null
            || !string.Equals(basedOn.TenderInvitationId, invitation!.Id, StringComparison.Ordinal)
            || !string.Equals(basedOn.OrgId, invitation.OrgId, StringComparison.Ordinal)
            || !string.Equals(basedOn.ProjectId, invitation.ProjectId, StringComparison.Ordinal))
        {
            return QuotationOutcome.Fail(QuotationFailures.NotFound, "The quotation is not available.");
        }

        if (!string.Equals(basedOn.Status, QuotationStatuses.Submitted, StringComparison.Ordinal))
        {
            return QuotationOutcome.Fail(QuotationFailures.InvalidTransition, "A revision starts from a submitted quotation.");
        }

        if (existing.Any(quotation =>
                string.Equals(quotation.TenderInvitationId, invitation.Id, StringComparison.Ordinal)
                && string.Equals(quotation.Status, QuotationStatuses.Draft, StringComparison.Ordinal)))
        {
            return QuotationOutcome.Fail(QuotationFailures.DraftOpen, "A draft revision is already open.");
        }

        if (existing.Any(quotation =>
                string.Equals(quotation.TenderInvitationId, invitation.Id, StringComparison.Ordinal)
                && quotation.VersionNo > basedOn.VersionNo))
        {
            return QuotationOutcome.Fail(QuotationFailures.StaleVersion, "The revision must start from the latest submitted version.");
        }

        var header = new QuotationDraftInput(
            invitation.Id,
            null,
            null,
            basedOn.ProposedDurationMonths,
            basedOn.PaymentTermsText,
            basedOn.ValidityDays,
            basedOn.ProposedStartDate,
            basedOn.EstimatedCompletionDate,
            []);
        var quotation = NewHeader(
            actor,
            invitation,
            header,
            ids,
            now,
            basedOn.VersionNo + 1,
            basedOn.Id,
            basedLines,
            basedOn.TotalBidMinorUnits);
        var lines = basedLines.Select(line => new QuotationLineItem
        {
            Id = ids.NewLineId(),
            QuotationId = quotation.Id,
            ItemCode = line.ItemCode,
            Description = line.Description,
            Unit = line.Unit,
            Quantity = line.Quantity,
            RateMinorUnits = line.RateMinorUnits,
            AmountMinorUnits = line.AmountMinorUnits,
            IsOptional = line.IsOptional,
            SortOrder = line.SortOrder
        }).ToArray();
        return QuotationOutcome.Ready(quotation, lines);
    }

    public static QuotationOutcome Read(
        InvitationActor actor,
        TenderInvitation? invitation,
        Quotation? quotation,
        IReadOnlyList<QuotationLineItem> lines,
        IReadOnlyList<OrganisationMembership> memberships)
    {
        var gate = Authorize(actor, invitation, memberships, null, null);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (quotation is null
            || !string.Equals(quotation.TenderInvitationId, invitation!.Id, StringComparison.Ordinal)
            || !string.Equals(quotation.OrgId, invitation.OrgId, StringComparison.Ordinal))
        {
            return QuotationOutcome.Fail(QuotationFailures.NotFound, "The quotation is not available.");
        }

        var ownLines = lines
            .Where(line => string.Equals(line.QuotationId, quotation.Id, StringComparison.Ordinal))
            .ToArray();
        return QuotationOutcome.Ready(quotation, ownLines);
    }

    public static QuotationOutcome ListOwn(
        InvitationActor actor,
        TenderInvitation? invitation,
        IReadOnlyList<Quotation> quotations,
        IReadOnlyList<OrganisationMembership> memberships)
    {
        var gate = Authorize(actor, invitation, memberships, null, null);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var history = quotations
            .Where(quotation =>
                string.Equals(quotation.TenderInvitationId, invitation!.Id, StringComparison.Ordinal)
                && string.Equals(quotation.OrgId, invitation.OrgId, StringComparison.Ordinal))
            .OrderBy(quotation => quotation.VersionNo)
            .ToArray();
        return QuotationOutcome.Versions(history);
    }

    private static QuotationOutcome Authorize(
        InvitationActor actor,
        TenderInvitation? invitation,
        IReadOnlyList<OrganisationMembership> memberships,
        string? clientOrganisationId,
        string? clientProjectId)
    {
        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return QuotationOutcome.Fail(QuotationFailures.Unauthenticated, "Authentication is required.");
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            return QuotationOutcome.Fail(QuotationFailures.WrongRole, "This action is limited to the contractor PM.");
        }

        if (!string.IsNullOrWhiteSpace(clientOrganisationId))
        {
            return QuotationOutcome.Fail(
                QuotationFailures.ClientOrganisationRejected,
                "The organisation is taken from the stored invitation.");
        }

        if (!string.IsNullOrWhiteSpace(clientProjectId))
        {
            return QuotationOutcome.Fail(
                QuotationFailures.ClientProjectRejected,
                "The project is taken from the stored invitation.");
        }

        if (invitation is null
            || !PrivateInvitationRules.ActivePmOrgIds(actor.UserId, memberships)
                .Contains(invitation.OrgId, StringComparer.Ordinal))
        {
            return QuotationOutcome.Fail(QuotationFailures.NotFound, "The quotation is not available.");
        }

        return QuotationOutcome.Ready(new Quotation
        {
            Id = "unused",
            TenderInvitationId = invitation.Id,
            ProjectId = invitation.ProjectId,
            OrgId = invitation.OrgId,
            SubmittedByUserId = actor.UserId,
            QuotationRefNo = "unused",
            PaymentTermsText = "unused",
            Status = QuotationStatuses.Draft
        }, []);
    }

    private static QuotationOutcome RequireOwnDraft(Quotation? quotation, TenderInvitation invitation, long expectedRowVersion)
    {
        if (quotation is null
            || !string.Equals(quotation.TenderInvitationId, invitation.Id, StringComparison.Ordinal)
            || !string.Equals(quotation.OrgId, invitation.OrgId, StringComparison.Ordinal)
            || !string.Equals(quotation.ProjectId, invitation.ProjectId, StringComparison.Ordinal))
        {
            return QuotationOutcome.Fail(QuotationFailures.NotFound, "The quotation is not available.");
        }

        if (!string.Equals(quotation.Status, QuotationStatuses.Draft, StringComparison.Ordinal) || quotation.SubmittedAt is not null)
        {
            return QuotationOutcome.Fail(QuotationFailures.Immutable, "A submitted quotation revision cannot be changed.");
        }

        if (!RecordVersion.IsCurrent(expectedRowVersion, quotation.RowVersion))
        {
            return QuotationOutcome.Fail(QuotationFailures.StaleVersion, "The quotation version changed before it was saved.");
        }

        return QuotationOutcome.Ready(quotation, []);
    }

    private static Quotation NewHeader(
        InvitationActor actor,
        TenderInvitation invitation,
        QuotationDraftInput input,
        IQuotationIdGenerator ids,
        DateTimeOffset now,
        int version,
        string? supersedes,
        IReadOnlyList<QuotationLineItem> lines,
        long total) => new()
    {
        Id = ids.NewQuotationId(),
        TenderInvitationId = invitation.Id,
        ProjectId = invitation.ProjectId,
        OrgId = invitation.OrgId,
        SubmittedByUserId = actor.UserId!,
        QuotationRefNo = ids.NewQuotationRef(),
        TotalBidMinorUnits = total,
        ProposedDurationMonths = input.ProposedDurationMonths!.Value,
        PaymentTermsText = input.PaymentTermsText!.Trim(),
        ValidityDays = input.ValidityDays!.Value,
        Status = QuotationStatuses.Draft,
        BoqFileUrl = null,
        CreatedAt = now,
        UpdatedAt = now,
        VersionNo = version,
        SupersedesQuotationId = supersedes,
        ProposedStartDate = input.ProposedStartDate!.Value,
        EstimatedCompletionDate = input.EstimatedCompletionDate!.Value,
        SubmittedAt = null,
        RowVersion = RecordVersion.Initial
    };

    private static LineBuild BuildLines(QuotationDraftInput input, IQuotationIdGenerator ids, string? quotationId)
    {
        if (input.ProposedDurationMonths is not int months || months < 1)
        {
            return LineBuild.Fail(QuotationFailures.InvalidMetadata, "A proposed duration of at least one month is required.");
        }

        if (string.IsNullOrWhiteSpace(input.PaymentTermsText))
        {
            return LineBuild.Fail(QuotationFailures.InvalidMetadata, "Payment terms are required.");
        }

        if (input.ValidityDays is not int validity || validity < 1)
        {
            return LineBuild.Fail(QuotationFailures.InvalidMetadata, "A validity period is required.");
        }

        if (input.ProposedStartDate is not DateOnly start || input.EstimatedCompletionDate is not DateOnly completion || completion < start)
        {
            return LineBuild.Fail(QuotationFailures.InvalidMetadata, "The proposed dates are not valid.");
        }

        if (input.Lines is null || input.Lines.Count == 0)
        {
            return LineBuild.Fail(QuotationFailures.InvalidMetadata, "At least one BOQ line is required.");
        }

        var lines = new List<QuotationLineItem>(input.Lines.Count);
        long total = 0;
        foreach (var inputLine in input.Lines)
        {
            var code = inputLine.ItemCode?.Trim();
            var description = inputLine.Description?.Trim();
            var unit = inputLine.Unit?.Trim();
            if (string.IsNullOrEmpty(code) || code.Length > 32
                || string.IsNullOrEmpty(description) || description.Length > 255
                || string.IsNullOrEmpty(unit) || unit.Length > 32
                || inputLine.SortOrder < 0)
            {
                return LineBuild.Fail(QuotationFailures.InvalidMetadata, "A BOQ line is incomplete.");
            }

            if (!TryParseQuantity(inputLine.Quantity, out var quantity))
            {
                return LineBuild.Fail(QuotationFailures.InvalidMetadata, "The BOQ quantity is not valid.");
            }

            if (!TryParseOptionalMoney(inputLine.RateMinorUnits, out var rate, out var moneyError)
                || !TryParseOptionalMoney(inputLine.AmountMinorUnits, out var amount, out moneyError))
            {
                return LineBuild.Fail(QuotationFailures.InvalidMoney, moneyError ?? "The line amount is not valid.");
            }

            if (rate is not null && amount is null)
            {
                return LineBuild.Fail(
                    QuotationFailures.InvalidMoney,
                    "A rate without an amount is not an unpriced line.");
            }

            if (amount is long priced)
            {
                try
                {
                    total = checked(total + priced);
                }
                catch (OverflowException)
                {
                    return LineBuild.Fail(QuotationFailures.InvalidMoney, "The quotation total is outside signed 64-bit minor units.");
                }
            }

            lines.Add(new QuotationLineItem
            {
                Id = ids.NewLineId(),
                QuotationId = quotationId ?? "pending",
                ItemCode = code,
                Description = description,
                Unit = unit,
                Quantity = quantity,
                RateMinorUnits = rate,
                AmountMinorUnits = amount,
                IsOptional = inputLine.IsOptional,
                SortOrder = inputLine.SortOrder
            });
        }

        return new LineBuild(true, QuotationOutcome.Fail(QuotationFailures.InvalidMetadata, string.Empty), lines, total);
    }

    private static bool TryParseOptionalMoney(string? wire, out long? amount, out string? error)
    {
        if (wire is null)
        {
            amount = null;
            error = null;
            return true;
        }

        if (!LkrMinorUnits.TryParseNonNegativeWire(wire, out var parsed, out error))
        {
            amount = null;
            return false;
        }

        amount = parsed.Value;
        return true;
    }

    public static bool TryDraftQuantity(string text, out decimal quantity) => TryParseQuantity(text, out quantity);

    private static bool TryParseQuantity(string? text, out decimal quantity)
    {
        quantity = 0;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed)
            || trimmed.Any(character => character is 'e' or 'E' or ',' or '+' or ' '))
        {
            return false;
        }

        var separator = trimmed.IndexOf('.');
        if (separator >= 0 && trimmed.Length - separator - 1 > 2)
        {
            return false;
        }

        if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out quantity))
        {
            return false;
        }

        return quantity > 0 && quantity < 10_000_000_000m;
    }

    private static Quotation Copy(Quotation source) => new()
    {
        Id = source.Id,
        TenderInvitationId = source.TenderInvitationId,
        ProjectId = source.ProjectId,
        OrgId = source.OrgId,
        SubmittedByUserId = source.SubmittedByUserId,
        QuotationRefNo = source.QuotationRefNo,
        TotalBidMinorUnits = source.TotalBidMinorUnits,
        ProposedDurationMonths = source.ProposedDurationMonths,
        PaymentTermsText = source.PaymentTermsText,
        ValidityDays = source.ValidityDays,
        Status = source.Status,
        BoqFileUrl = source.BoqFileUrl,
        CreatedAt = source.CreatedAt,
        UpdatedAt = source.UpdatedAt,
        VersionNo = source.VersionNo,
        SupersedesQuotationId = source.SupersedesQuotationId,
        ProposedStartDate = source.ProposedStartDate,
        EstimatedCompletionDate = source.EstimatedCompletionDate,
        SubmittedAt = source.SubmittedAt,
        RowVersion = source.RowVersion
    };

    private readonly record struct LineBuild(bool Succeeded, QuotationOutcome Outcome, List<QuotationLineItem> Lines, long Total)
    {
        public static LineBuild Fail(string failure, string message) =>
            new(false, QuotationOutcome.Fail(failure, message), [], 0);
    }
}
