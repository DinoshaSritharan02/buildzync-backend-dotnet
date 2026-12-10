using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Documents;

/// <summary>
/// Access-filtered downloads for controlled documents (M6-05).
/// Owner/Supervisor see published revisions only; PM may read internal; Admin denied private files.
/// </summary>
public static class DocumentAccessPolicy
{
    public static DocumentsResult<DocumentAccessGrant> AuthorizeDownload(
        ActorContext actor,
        ProjectDocument document,
        DocumentRevision revision,
        DateTimeOffset now,
        TimeSpan? ttl = null)
    {
        if (revision.DocumentId != document.Id || revision.ProjectId != document.ProjectId)
        {
            return DocumentsResult<DocumentAccessGrant>.Fail(
                DocumentsErrorCode.ValidationFailed,
                "Revision does not belong to the supplied document.");
        }

        if (!CanDownload(actor, document, revision))
        {
            return DocumentsResult<DocumentAccessGrant>.Fail(
                DocumentsErrorCode.ForbiddenDownload,
                $"Actor '{actor.UserId}' cannot download revision '{revision.Id}'.");
        }

        return DocumentsResult<DocumentAccessGrant>.Ok(
            new DocumentAccessGrant(
                revision.Id,
                revision.FileAssetId,
                actor.UserId,
                now.Add(ttl ?? TimeSpan.FromMinutes(5)),
                Purpose: "authorised-document-download"));
    }

    public static DocumentsResult<object> RejectPublicUrlAccess(string? candidateUrlOrKey) =>
        DocumentsResult<object>.Fail(
            DocumentsErrorCode.PublicUrlForbidden,
            string.IsNullOrWhiteSpace(candidateUrlOrKey)
                ? "Public URL download is forbidden; use authorised short-lived grants."
                : $"Public/direct access to '{candidateUrlOrKey}' is forbidden; use authorised grants.");

    public static bool CanDownload(
        ActorContext actor,
        ProjectDocument document,
        DocumentRevision revision) =>
        actor.Role switch
        {
            ActorRole.ContractorPm =>
                actor.IsAssignedTo(document.ProjectId) &&
                revision.PublicationState is DocumentPublicationState.Internal
                    or DocumentPublicationState.Published
                    or DocumentPublicationState.Superseded
                    or DocumentPublicationState.Withdrawn,

            ActorRole.SiteSupervisor =>
                actor.IsAssignedTo(document.ProjectId) &&
                revision.PublicationState == DocumentPublicationState.Published &&
                document.OwnerPublicationStatus == OwnerPublicationStatus.Published,

            ActorRole.ProjectOwner =>
                actor.IsAssignedTo(document.ProjectId) &&
                revision.PublicationState == DocumentPublicationState.Published &&
                document.OwnerPublicationStatus == OwnerPublicationStatus.Published,

            // Admin: metadata only — no private drawing download by default
            ActorRole.PlatformAdmin => false,

            _ => false
        };
}
