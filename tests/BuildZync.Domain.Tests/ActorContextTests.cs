using BuildZync.Domain.Common;

namespace BuildZync.Domain.Tests;

public class ActorContextTests
{
    [Fact]
    public void SiteSupervisor_Assignment_Is_Project_Scoped()
    {
        var projectId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var actor = new ActorContext(
            Guid.NewGuid(),
            ActorRole.SiteSupervisor,
            Guid.NewGuid(),
            [projectId],
            MfaVerified: false);

        Assert.True(actor.IsAssignedTo(projectId));
        Assert.False(actor.IsAssignedTo(Guid.NewGuid()));
        Assert.False(actor.IsPlatformAdminWithMfa);
    }

    [Fact]
    public void PlatformAdmin_Requires_Mfa_Flag()
    {
        var withoutMfa = new ActorContext(
            Guid.NewGuid(),
            ActorRole.PlatformAdmin,
            null,
            [],
            MfaVerified: false);

        var withMfa = withoutMfa with { MfaVerified = true };

        Assert.False(withoutMfa.IsPlatformAdminWithMfa);
        Assert.True(withMfa.IsPlatformAdminWithMfa);
    }
}
