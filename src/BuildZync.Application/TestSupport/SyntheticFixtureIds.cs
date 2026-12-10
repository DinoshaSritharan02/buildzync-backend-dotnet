namespace BuildZync.Application.TestSupport;

/// <summary>
/// Stable synthetic identity GUIDs for auth-independent Active Project tests (M0-10).
/// Must never be treated as production Auth or a real ACTIVE activation bypass.
/// </summary>
public static class SyntheticFixtureIds
{
    public static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    public static readonly Guid OrganisationId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    public static readonly Guid OwnerUserId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    public static readonly Guid ContractorPmUserId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    public static readonly Guid SupervisorUserId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    public static readonly Guid UnassignedSupervisorUserId = Guid.Parse("66666666-6666-4666-8666-666666666666");
    public static readonly Guid AdminUserId = Guid.Parse("77777777-7777-4777-8777-777777777777");
    public static readonly Guid FoundationMilestoneId = Guid.Parse("88888888-8888-4888-8888-888888888888");
    public static readonly Guid SuperstructureMilestoneId = Guid.Parse("99999999-9999-4999-8999-999999999999");
}
