namespace BuildZync.Domain.Modules.FieldOperations.Media;

public static class MediaErrorCode
{
    public const string InvalidFileType = "MEDIA_INVALID_FILE_TYPE";
    public const string FileTooLarge = "MEDIA_FILE_TOO_LARGE";
    public const string UnauthorizedDownload = "MEDIA_UNAUTHORIZED_DOWNLOAD";
    public const string IntentNotPending = "MEDIA_INTENT_NOT_PENDING";
    public const string EvidenceAlreadySubmitted = "MEDIA_EVIDENCE_ALREADY_SUBMITTED";
    public const string AssetNotActive = "MEDIA_ASSET_NOT_ACTIVE";
    public const string PublicUrlForbidden = "MEDIA_PUBLIC_URL_FORBIDDEN";
    public const string ActorNotInScope = "MEDIA_ACTOR_NOT_IN_SCOPE";
}
