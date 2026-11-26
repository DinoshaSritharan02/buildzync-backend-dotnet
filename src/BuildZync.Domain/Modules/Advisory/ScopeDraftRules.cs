using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Modules.Advisory;

public static class ScopeDraftRules
{
    public const string SchemaVersion = "buildzync.internal.ai-02.v1";

    private static readonly string[] Locales = ["en", "ta", "si"];

    public static ScopeDraftOutcome Draft(
        InvitationActor actor,
        Project? project,
        ScopeDraftInput input,
        AiQuotaDecision quota)
    {
        if (!AdvisorySafety.AuthorizeOwner(actor, input.ClientOwnerUserId, out var failure, out var message))
        {
            return ScopeDraftOutcome.Fail(failure!, message!);
        }

        if (!string.IsNullOrWhiteSpace(input.ProjectId)
            && (project is null || !string.Equals(project.Id, input.ProjectId, StringComparison.Ordinal)
                || !string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal)))
        {
            return ScopeDraftOutcome.Fail(AdvisoryFailures.NotOwner, "The project is not available.");
        }

        var locale = input.Locale?.Trim();
        if (locale is not null && !Locales.Contains(locale, StringComparer.Ordinal))
        {
            return ScopeDraftOutcome.Fail(AdvisoryFailures.InvalidInput, "The scope locale is not valid.");
        }

        if (!AdvisorySafety.TryLabel(project is null ? input.ProjectType : project.ProjectType, out var projectType)
            || !AdvisorySafety.TryLabel(project is null ? input.District : project.District, out var district)
            || !AdvisorySafety.TryLabel(project is null ? input.Location : project.Location, out var location)
            || !AdvisorySafety.TryOwnerText(input.OwnerDescription, out var description, out var discardedLines)
            || !AdvisorySafety.TryOwnerText(input.TimelineNote, out var timeline, out var discardedTimeline)
            || !AdvisorySafety.TryItems(input.WorkAreas, 20, 80, out var workAreas)
            || !AdvisorySafety.TryItems(input.Preferences, 20, 80, out var preferences))
        {
            return ScopeDraftOutcome.Fail(AdvisoryFailures.InvalidInput, "The scope request is not valid.");
        }

        discardedLines += discardedTimeline;
        if (projectType is null && district is null && description is null && workAreas.Count == 0)
        {
            return ScopeDraftOutcome.Fail(AdvisoryFailures.IncompleteInput, "The scope request has no project facts to draft from.");
        }

        var limitations = new List<string>
        {
            "This draft is advisory. It was not saved to the project and no tender was issued.",
            "No site measurement, soil report, structural calculation, or statutory approval was generated."
        };
        if (locale is "ta" or "si")
        {
            limitations.Add("The requested locale was accepted. No approved translation provider is configured, so this draft does not translate the supplied text.");
        }

        if (quota.State == AdvisoryLabels.QuotaUnset)
        {
            limitations.Add("Usage quota policy is unset. The physical requests_per_hour default was not applied.");
        }

        var clarifications = new List<string>();
        if (projectType is null)
        {
            clarifications.Add("Which project type applies?");
        }

        if (district is null)
        {
            clarifications.Add("Which district applies?");
        }

        if (workAreas.Count == 0)
        {
            clarifications.Add("Which rooms or work areas are included?");
        }

        if (timeline is null)
        {
            clarifications.Add("What timeline is requested?");
        }

        if (discardedLines > 0)
        {
            clarifications.Add("An instruction-like line was discarded and was not applied.");
        }

        var sections = new List<ScopeSection>
        {
            new(
                "project-summary",
                projectType is null && district is null && location is null ? AdvisoryLabels.Suggestion : AdvisoryLabels.SuppliedFact,
                JoinFacts(
                    ("Project type", projectType),
                    ("District", district),
                    ("Location", location)) ?? "Project type, district, and location were not supplied."),
            new(
                "owner-description",
                description is null ? AdvisoryLabels.Suggestion : AdvisoryLabels.SuppliedFact,
                description ?? "No owner description was supplied."),
            new(
                "scope-of-work",
                workAreas.Count == 0 ? AdvisoryLabels.Suggestion : AdvisoryLabels.SuppliedFact,
                workAreas.Count == 0 ? "No work areas were supplied." : string.Join("; ", workAreas)),
            new(
                "work-categories",
                projectType is null ? AdvisoryLabels.Suggestion : AdvisoryLabels.SuppliedFact,
                projectType ?? "No work category was supplied."),
            new(
                "material-preferences",
                preferences.Count == 0 ? AdvisoryLabels.Suggestion : AdvisoryLabels.SuppliedFact,
                preferences.Count == 0
                    ? "No material preference was supplied. No material specification was generated."
                    : string.Join("; ", preferences)),
            new(
                "assumptions",
                AdvisoryLabels.Suggestion,
                "No site measurement, soil report, structural calculation, or building approval was supplied."),
            new(
                "clarifications",
                AdvisoryLabels.Suggestion,
                clarifications.Count == 0 ? "No clarification was generated from missing fields." : string.Join(" ", clarifications)),
            new("exclusions", AdvisoryLabels.Suggestion, "This draft excludes quantities, rates, building approval, and engineering certification."),
            new(
                "professional-verification",
                AdvisoryLabels.NeedsVerification,
                "A qualified professional must verify the design, structure, services, and approvals before this text is saved or shared.")
        };
        if (timeline is not null)
        {
            sections.Add(new ScopeSection("timeline", AdvisoryLabels.SuppliedFact, timeline));
        }

        return ScopeDraftOutcome.Ready(AdvisoryDisposition.Ephemeral(SchemaVersion, quota), sections, limitations);
    }

    private static string? JoinFacts(params (string Label, string? Value)[] facts)
    {
        var present = facts.Where(fact => fact.Value is not null).Select(fact => fact.Label + ": " + fact.Value).ToArray();
        return present.Length == 0 ? null : string.Join(". ", present) + ".";
    }
}
