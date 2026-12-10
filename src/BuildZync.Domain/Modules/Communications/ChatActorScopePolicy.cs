using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Communications;

/// <summary>M6-16 project-scoped chat participation.</summary>
public static class ChatActorScopePolicy
{
    public static CommunicationsResult<ActorContext> EnsureAssignedToProject(
        ActorContext actor,
        Guid projectId)
    {
        if (actor.Role == ActorRole.PlatformAdmin)
        {
            return CommunicationsResult<ActorContext>.Fail(
                CommunicationsErrorCode.MembershipDenied,
                "Platform Admin cannot participate in private project chat.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return CommunicationsResult<ActorContext>.Fail(
                CommunicationsErrorCode.CrossProjectDenied,
                $"Actor '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return CommunicationsResult<ActorContext>.Ok(actor);
    }

    public static bool IsRoleAllowedOnThread(ActorRole role, ProjectChatThread thread) =>
        thread.Visibility switch
        {
            ChatThreadVisibility.OwnerAndPm =>
                role is ActorRole.ProjectOwner or ActorRole.ContractorPm,

            ChatThreadVisibility.InternalOnly =>
                role is ActorRole.ContractorPm or ActorRole.SiteSupervisor,

            _ => false
        };
}
