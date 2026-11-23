namespace BuildZync.Domain.Modules.Communications;

public static class CommunicationsErrorCode
{
    public const string ValidationFailed = "CHAT_VALIDATION_FAILED";
    public const string ActorNotInScope = "CHAT_ACTOR_NOT_IN_SCOPE";
    public const string CrossProjectDenied = "CHAT_CROSS_PROJECT_DENIED";
    public const string MembershipDenied = "CHAT_MEMBERSHIP_DENIED";
    public const string MessageImmutable = "CHAT_MESSAGE_IMMUTABLE";
    public const string DuplicateOutbox = "CHAT_DUPLICATE_OUTBOX";
}
