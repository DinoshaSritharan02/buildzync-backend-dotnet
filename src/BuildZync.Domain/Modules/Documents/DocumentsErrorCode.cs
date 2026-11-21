namespace BuildZync.Domain.Modules.Documents;

public static class DocumentsErrorCode
{
    public const string ValidationFailed = "DOC_VALIDATION_FAILED";
    public const string ActorNotInScope = "DOC_ACTOR_NOT_IN_SCOPE";
    public const string InvalidState = "DOC_INVALID_STATE";
    public const string UploadNotPublish = "DOC_UPLOAD_NOT_PUBLISH";
    public const string DuplicateRevision = "DOC_DUPLICATE_REVISION";
    public const string ForbiddenDownload = "DOC_FORBIDDEN_DOWNLOAD";
    public const string PublicUrlForbidden = "DOC_PUBLIC_URL_FORBIDDEN";
    public const string AcknowledgementNotRequired = "DOC_ACK_NOT_REQUIRED";
    public const string UnpublishedRevision = "DOC_UNPUBLISHED_REVISION";
}
