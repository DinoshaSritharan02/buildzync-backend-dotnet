using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Modules.Advisory;

public static class ContractorMatchRules
{
    public const string SchemaVersion = "buildzync.internal.ai-01.v1";

    public static MatchOutcome Match(
        InvitationActor actor,
        Project? project,
        MatchInput input,
        IReadOnlyList<Organisation> organisations,
        DateOnly asOf,
        AiQuotaDecision quota)
    {
        if (!AdvisorySafety.AuthorizeOwner(actor, input.ClientOwnerUserId, out var failure, out var message))
        {
            return MatchOutcome.Fail(failure!, message!);
        }

        if (!string.IsNullOrWhiteSpace(input.ClientOrganisationId))
        {
            return MatchOutcome.Fail(
                AdvisoryFailures.ClientOrganisationRejected,
                "Organisation selection is not taken from the client.");
        }

        if (!string.IsNullOrWhiteSpace(input.ProjectId)
            && (project is null || !string.Equals(project.Id, input.ProjectId, StringComparison.Ordinal)
                || !string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal)))
        {
            return MatchOutcome.Fail(AdvisoryFailures.NotOwner, "The project is not available.");
        }

        if (!AdvisorySafety.TryLabel(project is null ? input.District : project.District, out var district)
            || !AdvisorySafety.TryLabel(project is null ? input.ProjectType : project.ProjectType, out var projectType)
            || !AdvisorySafety.TryLabel(input.CidaGrade, out var grade)
            || !AdvisorySafety.TryOwnerText(input.ScopeText, out var scopeText, out _))
        {
            return MatchOutcome.Fail(AdvisoryFailures.InvalidInput, "The match request is not valid.");
        }

        var limitations = new List<string>
        {
            "Display order is organisation id and is not a relevance rank.",
            "No invitation was created.",
            "Firms that are unverified, expired, or outside the supplied district, project type, or CIDA grade are omitted."
        };
        if (quota.State == AdvisoryLabels.QuotaUnset)
        {
            limitations.Add("Usage quota policy is unset. The physical requests_per_hour default was not applied.");
        }

        if (project is not null
            && !string.IsNullOrWhiteSpace(input.District)
            && !string.Equals(input.District.Trim(), project.District, StringComparison.Ordinal))
        {
            limitations.Add("The stored project district was used.");
        }

        if (district is null && projectType is null && grade is null)
        {
            limitations.Add("District, project type, and CIDA grade were absent, so no firm was recommended.");
            return MatchOutcome.Ready(AdvisoryDisposition.Ephemeral(SchemaVersion, quota), [], limitations);
        }

        var recommendations = organisations
            .Where(organisation => PrivateInvitationRules.IsEligible(organisation, asOf))
            .Where(organisation => district is null || organisation.ServiceDistricts.Contains(district, StringComparer.Ordinal))
            .Where(organisation => projectType is null || organisation.ServiceCategories.Contains(projectType, StringComparer.Ordinal))
            .Where(organisation => grade is null || string.Equals(organisation.CidaGrade, grade, StringComparison.Ordinal))
            .OrderBy(organisation => organisation.Id, StringComparer.Ordinal)
            .Select(organisation => ToRecommendation(organisation, district, projectType, grade, scopeText))
            .ToArray();
        if (recommendations.Length == 0)
        {
            limitations.Add("No eligible firm matched the supplied district, project type, and CIDA grade.");
        }

        return MatchOutcome.Ready(AdvisoryDisposition.Ephemeral(SchemaVersion, quota), recommendations, limitations);
    }

    private static MatchRecommendation ToRecommendation(
        Organisation organisation,
        string? district,
        string? projectType,
        string? grade,
        string? scopeText)
    {
        var scopeMatched = scopeText is not null
            && organisation.ServiceCategories.Any(category =>
                category.Length >= 3 && scopeText.Contains(category, StringComparison.OrdinalIgnoreCase));
        var factors = new List<MatchFactor>
        {
            new("verification", "Verified and current on the eligibility date.", "matched"),
            new("district", district ?? "No district was supplied.", district is null ? "missing" : "matched"),
            new("project-type", projectType ?? "No project type was supplied.", projectType is null ? "missing" : "matched"),
            new("scope-keywords", scopeMatched ? "A stored service category appears in the owner text." : "No stored service category was found in the owner text.", scopeText is null || !scopeMatched ? "missing" : "matched"),
            new("cida-grade", organisation.CidaGrade, grade is null ? "disclosed" : "matched"),
            new("experience", organisation.ExperienceYears + " years, " + organisation.CompletedBuildsCount + " completed builds.", "disclosed"),
            new("budget", "No approved budget-to-firm rule exists. OP-01 remains open.", "not-applied")
        };
        var missing = new List<string> { "Organisation portfolio items were not used.", "No approved match score exists." };
        if (scopeText is null || !scopeMatched)
        {
            missing.Add("Scope keyword evidence is missing.");
        }

        return new MatchRecommendation(
            organisation.Id,
            organisation.TradingName,
            organisation.CidaGrade,
            organisation.LocationSummary,
            organisation.ServiceCategories.ToArray(),
            organisation.ServiceDistricts.ToArray(),
            organisation.ExperienceYears,
            organisation.CompletedBuildsCount,
            organisation.VerifiedScopeLabel,
            factors,
            missing,
            [
                new("organisations.verification_state", "Eligibility uses the stored verification state and expiry."),
                new("organisations.service_districts", "District matching uses the stored service districts."),
                new("organisations.service_categories", "Project type matching uses the stored service categories."),
                new("organisations.cida_grade", "The stored CIDA grade is disclosed."),
                new("organisations.experience_years", "Stored experience is disclosed and is not a score."),
                new("organisations.trading_name", "The public trading name is disclosed.")
            ]);
    }
}
