using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>
/// Private object download policy (M5-02). Authorises short-lived grants only;
/// rejects public URL / unauthorized downloads.
/// </summary>
public static class PrivateObjectAccessPolicy
{
    public static MediaResult<ObjectAccessGrant> AuthorizeDownload(
        ActorContext actor,
        FileAsset asset,
        DateTimeOffset now,
        TimeSpan? ttl = null)
    {
        if (asset.StorageState != FileStorageState.Active)
        {
            return MediaResult<ObjectAccessGrant>.Fail(
                MediaErrorCode.AssetNotActive,
                $"File asset '{asset.Id}' is not Active.");
        }

        if (!CanRead(actor, asset))
        {
            return MediaResult<ObjectAccessGrant>.Fail(
                MediaErrorCode.UnauthorizedDownload,
                $"Actor '{actor.UserId}' is not authorised to download file '{asset.Id}'.");
        }

        var grant = new ObjectAccessGrant(
            asset.Id,
            actor.UserId,
            now.Add(ttl ?? TimeSpan.FromMinutes(5)),
            Purpose: "authorised-download");

        return MediaResult<ObjectAccessGrant>.Ok(grant);
    }

    /// <summary>Object keys are private storage identifiers — never treat as public URLs.</summary>
    public static MediaResult<object> RejectPublicUrlAccess(string? candidateUrlOrKey) =>
        MediaResult<object>.Fail(
            MediaErrorCode.PublicUrlForbidden,
            string.IsNullOrWhiteSpace(candidateUrlOrKey)
                ? "Public URL download is forbidden; use authorised short-lived grants."
                : $"Public/direct access to '{candidateUrlOrKey}' is forbidden; use authorised grants.");

    public static bool CanRead(ActorContext actor, FileAsset asset)
    {
        if (actor.Role == ActorRole.PlatformAdmin)
        {
            return actor.IsPlatformAdminWithMfa
                && asset.AccessClass == FileAccessClass.AdminGovernance
                && asset.ProjectId is null;
        }

        return asset.AccessClass switch
        {
            FileAccessClass.OwnerPublished when actor.Role == ActorRole.ProjectOwner =>
                AssignedToAssetProject(actor, asset),

            FileAccessClass.OwnerPrivate when actor.Role == ActorRole.ProjectOwner =>
                asset.UploadedByUserId == actor.UserId && AssignedToAssetProject(actor, asset),

            FileAccessClass.SupervisorInternal when actor.Role == ActorRole.SiteSupervisor =>
                AssignedToAssetProject(actor, asset),

            FileAccessClass.ContractorPrivate when actor.Role == ActorRole.ContractorPm =>
                SameOrganisation(actor, asset) && ProjectScopeAllows(actor, asset),

            FileAccessClass.SupervisorInternal when actor.Role == ActorRole.ContractorPm =>
                SameOrganisation(actor, asset) && AssignedToAssetProject(actor, asset),

            FileAccessClass.OwnerPublished when actor.Role == ActorRole.ContractorPm =>
                SameOrganisation(actor, asset) && AssignedToAssetProject(actor, asset),

            _ => false
        };
    }

    private static bool AssignedToAssetProject(ActorContext actor, FileAsset asset) =>
        asset.ProjectId is Guid projectId && actor.IsAssignedTo(projectId);

    private static bool ProjectScopeAllows(ActorContext actor, FileAsset asset) =>
        asset.ProjectId is not Guid projectId || actor.IsAssignedTo(projectId);

    private static bool SameOrganisation(ActorContext actor, FileAsset asset) =>
        asset.OrganisationId is Guid orgId && actor.OrganisationId == orgId;
}
