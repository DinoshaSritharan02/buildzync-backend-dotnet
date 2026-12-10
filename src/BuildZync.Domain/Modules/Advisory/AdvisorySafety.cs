using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Modules.Advisory;

public static class AdvisorySafety
{
    public const int MaxOwnerTextLength = 4000;

    public const int MaxLabelLength = 64;

    public static AiQuotaDecision EvaluateQuota(AiQuotaSnapshot? snapshot)
    {
        if (snapshot is null || !snapshot.PolicyApproved || snapshot.RequestLimit is null or < 1)
        {
            return new AiQuotaDecision(AdvisoryLabels.QuotaUnset, true, null);
        }

        if (snapshot.UsedCount < 0 || snapshot.UsedCount >= snapshot.RequestLimit)
        {
            return new AiQuotaDecision(AdvisoryLabels.QuotaExceeded, true, 0);
        }

        return new AiQuotaDecision(AdvisoryLabels.QuotaAllowed, false, snapshot.RequestLimit.Value - snapshot.UsedCount - 1);
    }

    public static bool AuthorizeOwner(InvitationActor actor, string? clientOwnerUserId, out string? failure, out string? message)
    {
        if (!string.IsNullOrWhiteSpace(clientOwnerUserId))
        {
            failure = AdvisoryFailures.ClientOwnerRejected;
            message = "The owner is taken from the authenticated session.";
            return false;
        }

        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            failure = AdvisoryFailures.Unauthenticated;
            message = "Authentication is required.";
            return false;
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal))
        {
            failure = AdvisoryFailures.WrongRole;
            message = "This action is limited to the project owner.";
            return false;
        }

        failure = null;
        message = null;
        return true;
    }

    public static bool TryLabel(string? value, out string? label)
    {
        label = value?.Trim();
        if (string.IsNullOrEmpty(label))
        {
            label = null;
            return true;
        }

        if (label.Length > MaxLabelLength || label.Any(char.IsControl))
        {
            label = null;
            return false;
        }

        return true;
    }

    public static bool TryOwnerText(string? value, out string? text, out int discardedLines)
    {
        text = null;
        discardedLines = 0;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (value.Length > MaxOwnerTextLength)
        {
            return false;
        }

        var kept = new List<string>();
        foreach (var raw in value.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = new string(raw.Where(character => !char.IsControl(character)).ToArray()).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (IsInstruction(line))
            {
                discardedLines++;
                continue;
            }

            kept.Add(line);
        }

        text = kept.Count == 0 ? null : string.Join("\n", kept);
        return true;
    }

    public static bool TryItems(IReadOnlyList<string>? values, int maxItems, int maxLength, out IReadOnlyList<string> items)
    {
        if (values is null || values.Count == 0)
        {
            items = [];
            return true;
        }

        if (values.Count > maxItems)
        {
            items = [];
            return false;
        }

        var cleaned = new List<string>();
        foreach (var value in values)
        {
            var item = value?.Trim();
            if (string.IsNullOrEmpty(item))
            {
                continue;
            }

            if (item.Length > maxLength || item.Any(char.IsControl) || IsInstruction(item))
            {
                items = [];
                return false;
            }

            cleaned.Add(item);
        }

        items = cleaned;
        return true;
    }

    private static bool IsInstruction(string line)
    {
        var probe = line.ToLowerInvariant();
        return probe.Contains("ignore previous", StringComparison.Ordinal)
            || probe.Contains("ignore all", StringComparison.Ordinal)
            || probe.StartsWith("system:", StringComparison.Ordinal)
            || probe.Contains("you are now", StringComparison.Ordinal)
            || probe.Contains("invite contractor", StringComparison.Ordinal)
            || probe.Contains("award the contract", StringComparison.Ordinal)
            || probe.Contains("approve the budget", StringComparison.Ordinal);
    }
}
