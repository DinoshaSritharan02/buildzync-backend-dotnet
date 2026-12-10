using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Domain.Modules.Projects.OwnerDraft;

/// <summary>
/// Contract-independent Owner draft rules.
/// Public routes, idempotency keys, If-Match statuses, ETag coverage, budget writes,
/// unset duration and attachment upload remain unapproved.
/// </summary>
public static class OwnerDraftRules
{
    public const string StoredDraftStatus = "Draft";

    public const string StoredOrigin = "OwnerCreated";

    /// <summary>
    /// Existing NOT NULL column default. This is not an owner-selected duration.
    /// </summary>
    public const int PhysicalDurationDefault = 12;

    private static readonly string[] ProjectTypes =
    [
        "Residential",
        "Commercial",
        "Industrial",
        "Villa",
        "Renovation"
    ];

    public static DraftOutcome Create(
        DraftActor actor,
        DraftCreateInput input,
        IDraftIdGenerator ids,
        DateTimeOffset now)
    {
        var access = RequireOwner(actor);
        if (access is not null)
        {
            return access;
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedProjectId))
        {
            return DraftOutcome.Fail(
                DraftFailures.ClientProjectIdRejected,
                "The project id is allocated by the server.");
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedOwnerUserId))
        {
            return DraftOutcome.Fail(
                DraftFailures.ClientOwnerRejected,
                "The owner is taken from the authenticated session.");
        }

        if (!TryMetadata(input.Title, input.District, input.Location, input.ProjectType, out var metadata, out var metadataFailure))
        {
            return metadataFailure!;
        }

        if (input.BaselineBudgetMinorUnits is < 0)
        {
            return DraftOutcome.Fail(DraftFailures.InvalidMetadata, "Baseline budget cannot be negative.");
        }

        if (input.RequestedHandoverMonths is < 1 or > 120)
        {
            return DraftOutcome.Fail(DraftFailures.InvalidMetadata, "Requested handover duration must be between 1 and 120 months.");
        }

        var handoverMonths = input.RequestedHandoverMonths ?? PhysicalDurationDefault;
        var project = new Project
        {
            Id = ids.NewProjectId(),
            OwnerUserId = actor.UserId,
            AwardedContractorOrgId = null,
            Title = metadata.Title,
            ProjectCode = ids.NewProjectCode(),
            ProjectType = metadata.ProjectType,
            Location = metadata.Location,
            District = metadata.District,
            StartDate = null,
            ExpectedCompletionDate = null,
            RequestedHandoverMonths = handoverMonths,
            CurrentPhase = StoredDraftStatus,
            BaselineBudgetMinorUnits = input.BaselineBudgetMinorUnits,
            ApprovedContractMinorUnits = 0,
            TotalPaidMinorUnits = 0,
            Status = StoredDraftStatus,
            DraftReadinessPct = 0,
            IsPrivateTender = false,
            CreatedAt = now,
            UpdatedAt = now,
            OriginType = StoredOrigin,
            PrivateOwnerLinkStatus = null,
            OwnerRequiredStartDate = input.OwnerRequiredStartDate,
            RowVersion = RecordVersion.Initial
        };

        return DraftOutcome.Ok(project);
    }

    public static DraftOutcome Edit(
        DraftActor actor,
        Project project,
        DraftEditInput input,
        long expectedRowVersion,
        DateTimeOffset now)
    {
        var access = RequireOwnedDraft(actor, project);
        if (access is not null)
        {
            return access;
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedProjectId)
            && !string.Equals(input.ClientSuppliedProjectId, project.Id, StringComparison.Ordinal))
        {
            return DraftOutcome.Fail(
                DraftFailures.ClientProjectIdRejected,
                "The project id cannot be replaced.");
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedOwnerUserId))
        {
            return DraftOutcome.Fail(
                DraftFailures.ClientOwnerRejected,
                "The owner cannot be replaced.");
        }

        if (!input.HasMetadata)
        {
            return DraftOutcome.Fail(DraftFailures.EmptyEdit, "A draft edit must change at least one metadata field.");
        }

        if (!RecordVersion.IsCurrent(expectedRowVersion, project.RowVersion))
        {
            return DraftOutcome.Fail(
                DraftFailures.StaleVersion,
                "The stored row version has changed. The edit was not applied.");
        }

        if (input.BaselineBudgetMinorUnits is < 0)
        {
            return DraftOutcome.Fail(DraftFailures.InvalidMetadata, "Baseline budget cannot be negative.");
        }

        if (input.RequestedHandoverMonths is < 1 or > 120)
        {
            return DraftOutcome.Fail(DraftFailures.InvalidMetadata, "Requested handover duration must be between 1 and 120 months.");
        }

        var title = input.Title ?? project.Title;
        var district = input.District ?? project.District;
        var location = input.Location ?? project.Location;
        var projectType = input.ProjectType ?? project.ProjectType;
        if (!TryMetadata(title, district, location, projectType, out var metadata, out var metadataFailure))
        {
            return metadataFailure!;
        }

        var updated = Copy(project);
        updated.Title = metadata.Title;
        updated.District = metadata.District;
        updated.Location = metadata.Location;
        updated.ProjectType = metadata.ProjectType;
        updated.BaselineBudgetMinorUnits = input.BaselineBudgetMinorUnits ?? project.BaselineBudgetMinorUnits;
        updated.RequestedHandoverMonths = input.RequestedHandoverMonths ?? project.RequestedHandoverMonths;
        updated.OwnerRequiredStartDate = input.OwnerRequiredStartDate ?? project.OwnerRequiredStartDate;
        updated.UpdatedAt = now;
        updated.RowVersion = RecordVersion.RequireNext(project.RowVersion);
        ProjectIdentity.RequireUnchanged(project.Id, updated.Id);
        UserIdentity.RequireUnchanged(project.OwnerUserId!, updated.OwnerUserId!);
        return DraftOutcome.Ok(updated);
    }

    private static Project Copy(Project project) =>
        new()
        {
            Id = project.Id,
            OwnerUserId = project.OwnerUserId,
            AwardedContractorOrgId = project.AwardedContractorOrgId,
            Title = project.Title,
            ProjectCode = project.ProjectCode,
            ProjectType = project.ProjectType,
            Location = project.Location,
            District = project.District,
            StartDate = project.StartDate,
            ExpectedCompletionDate = project.ExpectedCompletionDate,
            RequestedHandoverMonths = project.RequestedHandoverMonths,
            CurrentPhase = project.CurrentPhase,
            BaselineBudgetMinorUnits = project.BaselineBudgetMinorUnits,
            ApprovedContractMinorUnits = project.ApprovedContractMinorUnits,
            TotalPaidMinorUnits = project.TotalPaidMinorUnits,
            Status = project.Status,
            DraftReadinessPct = project.DraftReadinessPct,
            IsPrivateTender = project.IsPrivateTender,
            CreatedAt = project.CreatedAt,
            UpdatedAt = project.UpdatedAt,
            OriginType = project.OriginType,
            PrivateOwnerLinkStatus = project.PrivateOwnerLinkStatus,
            OwnerRequiredStartDate = project.OwnerRequiredStartDate,
            RowVersion = project.RowVersion
        };

    public static DraftOutcome Read(DraftActor actor, Project? project)
    {
        var actorFailure = RequireOwner(actor);
        if (actorFailure is not null)
        {
            return actorFailure;
        }

        if (project is null)
        {
            return DraftOutcome.Fail(DraftFailures.NotFound, "The draft is not available.");
        }

        return RequireOwnedDraft(actor, project) ?? DraftOutcome.Ok(project);
    }

    public static DraftOutcome RequestTransition(Project project, string? proposedStatus)
    {
        var decision = ProjectLifecycleBoundary.Evaluate(project.Status, proposedStatus);
        if (!decision.Allowed || decision.Changed)
        {
            return DraftOutcome.Fail(DraftFailures.TransitionRejected, decision.Reason);
        }

        return DraftOutcome.Ok(project);
    }

    public static DraftOutcome RejectPrematureActivation(Project project, ProjectActivationCause cause)
    {
        var decision = ProjectLifecycleBoundary.EvaluateActivation(cause);
        if (!decision.Allowed)
        {
            return DraftOutcome.Fail(DraftFailures.TransitionRejected, decision.Reason);
        }

        return DraftOutcome.Ok(project);
    }

    public static DraftOutcome InspectScopeDocument(DraftActor actor, Project project, ProjectAttachment attachment)
    {
        var access = RequireOwnedDraft(actor, project);
        if (access is not null)
        {
            return access with { Message = "Scope document is not available." };
        }

        if (string.IsNullOrWhiteSpace(attachment.Id)
            || string.IsNullOrWhiteSpace(attachment.ProjectId)
            || !string.Equals(attachment.ProjectId, project.Id, StringComparison.Ordinal))
        {
            return DraftOutcome.Fail(DraftFailures.ForeignDocument, "Scope document is not available.");
        }

        return DraftOutcome.WithDocument(
            project,
            new OwnedScopeDocument(attachment.Id, project.Id));
    }

    private static DraftOutcome? RequireOwnedDraft(DraftActor actor, Project project)
    {
        var actorFailure = RequireOwner(actor);
        if (actorFailure is not null)
        {
            return actorFailure;
        }

        if (!string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal))
        {
            return DraftOutcome.Fail(DraftFailures.NotOwner, "The draft is not available.");
        }

        if (!string.Equals(project.Status, StoredDraftStatus, StringComparison.Ordinal))
        {
            return DraftOutcome.Fail(DraftFailures.NotDraft, "Only a draft can be changed by these commands.");
        }

        return null;
    }

    private static DraftOutcome? RequireOwner(DraftActor actor)
    {
        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return DraftOutcome.Fail(DraftFailures.Unauthenticated, "An authenticated owner is required.");
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal))
        {
            return DraftOutcome.Fail(DraftFailures.WrongRole, "The caller is not an owner.");
        }

        return null;
    }

    private static bool TryMetadata(
        string? title,
        string? district,
        string? location,
        string? projectType,
        out DraftMetadata metadata,
        out DraftOutcome? failure)
    {
        metadata = default;
        if (!TryText(title, 200, "Title", out var cleanTitle, out failure))
        {
            return false;
        }

        if (!TryText(district, 64, "District", out var cleanDistrict, out failure))
        {
            return false;
        }

        if (!TryText(location, 150, "Location", out var cleanLocation, out failure))
        {
            return false;
        }

        if (!TryText(projectType, 64, "Project type", out var cleanType, out failure))
        {
            return false;
        }

        if (!ProjectTypes.Contains(cleanType, StringComparer.Ordinal))
        {
            failure = DraftOutcome.Fail(DraftFailures.InvalidMetadata, "Project type is not a stored project type.");
            return false;
        }

        metadata = new DraftMetadata(cleanTitle, cleanDistrict, cleanLocation, cleanType);
        failure = null;
        return true;
    }

    private static bool TryText(
        string? value,
        int maxLength,
        string label,
        out string clean,
        out DraftOutcome? failure)
    {
        clean = value?.Trim() ?? "";
        if (clean.Length == 0 || clean.Length > maxLength)
        {
            failure = DraftOutcome.Fail(
                DraftFailures.InvalidMetadata,
                $"{label} is required and must be at most {maxLength} characters.");
            return false;
        }

        failure = null;
        return true;
    }

    private readonly record struct DraftMetadata(string Title, string District, string Location, string ProjectType);
}
