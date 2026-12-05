using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.Features.Communications;
using BuildZync.Application.Features.DecisionsVariations;
using BuildZync.Application.Features.Documents;
using BuildZync.Application.Features.FieldOperations;
using BuildZync.Application.Features.Finance;
using BuildZync.Application.Features.HandoverReviews;
using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Application.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace BuildZync.Application.DependencyInjection;

/// <summary>
/// Dev2 M0 composition helpers. Production hosts register governance policy only;
/// synthetic fixtures require an explicit non-production flag.
/// </summary>
public static class ExecutionModuleServiceCollectionExtensions
{
    public static IServiceCollection AddExecutionAndAdminPolicies(this IServiceCollection services)
    {
        services.AddSingleton<AdminMetadataProjectionPolicy>();
        services.AddSingleton<AdminAnnouncementProjectionPolicy>();
        services.AddSingleton<AdminSettingsProjectionPolicy>();
        services.AddSingleton<AdminUserOrgProjectionPolicy>();
        services.AddSingleton<RoleScopedPlanningProjectionPolicy>();
        services.AddSingleton<OwnerPublishedProjectionPolicy>();
        services.AddSingleton<OwnerPublishedDocumentProjectionPolicy>();
        services.AddSingleton<VariationProjectionPolicy>();
        services.AddSingleton<OwnerClaimProjectionPolicy>();
        services.AddSingleton<ChatProjectionPolicy>();
        services.AddSingleton<OwnerPublishedHandoverProjectionPolicy>();
        services.AddSingleton<ProjectCompletionProjectionPolicy>();
        services.AddSingleton<PaymentProofProjectionPolicy>();
        services.AddSingleton<RoleScopedLedgerProjectionPolicy>();
        services.AddSingleton<ISyntheticActorContextFactory, DisabledSyntheticActorContextFactory>();
        return services;
    }

    /// <summary>
    /// Registers fake Active Project read client for tests / local mocks only.
    /// </summary>
    public static IServiceCollection AddSyntheticExecutionFixtures(
        this IServiceCollection services,
        IHostEnvironment environment,
        bool enableSyntheticFixtures)
    {
        SyntheticFixtureEnvironment.EnsureAllowed(environment, enableSyntheticFixtures);

        if (SyntheticFixtureEnvironment.IsAllowed(environment, enableSyntheticFixtures))
        {
            services.RemoveAll<IActiveProjectReadClient>();
            services.RemoveAll<ISyntheticActorContextFactory>();
            services.RemoveAll<ITaskPlanningReadClient>();
            services.RemoveAll<ITaskQualityIssueWorkspace>();
            services.RemoveAll<IDailyReportWorkspace>();
            services.RemoveAll<IOwnerPublishedEvidenceReadClient>();
            services.RemoveAll<IDocumentWorkspace>();
            services.RemoveAll<IAttendanceWorkspace>();
            services.RemoveAll<IProcurementWorkspace>();
            services.RemoveAll<IVariationWorkspace>();
            services.RemoveAll<IClaimWorkspace>();
            services.RemoveAll<IChatWorkspace>();
            services.RemoveAll<IHandoverWorkspace>();
            services.RemoveAll<IPaymentProofWorkspace>();
            services.RemoveAll<IEvidenceMediaWorkspace>();
            services.RemoveAll<ITaskExecutionWorkspace>();
            services.RemoveAll<IMilestoneExecutionWorkspace>();
            services.RemoveAll<IAdminGovernanceWorkspace>();
            services.RemoveAll<IStaffingWorkspace>();
            services.RemoveAll<IForecastWorkspace>();
            // Factory delegates — avoid DI selecting the IEnumerable<T> constructor overload
            // with an empty sequence (would register a client with zero projects).
            services.AddSingleton<IActiveProjectReadClient>(_ => new FakeActiveProjectReadClient());
            services.AddSingleton<ISyntheticActorContextFactory>(_ => new SyntheticActorContextFactory());
            services.AddSingleton<ITaskPlanningReadClient>(_ => new FakeTaskPlanningReadClient());
            services.AddSingleton<ITaskQualityIssueWorkspace>(_ => new InMemoryTaskQualityIssueWorkspace());
            services.AddSingleton<IDailyReportWorkspace>(_ => new InMemoryDailyReportWorkspace());
            services.AddSingleton<IOwnerPublishedEvidenceReadClient>(_ => new FakeOwnerPublishedEvidenceReadClient());
            services.AddSingleton<IDocumentWorkspace>(_ => new InMemoryDocumentWorkspace());
            services.AddSingleton<IAttendanceWorkspace>(_ => new InMemoryAttendanceWorkspace());
            services.AddSingleton<IProcurementWorkspace>(_ => new InMemoryProcurementWorkspace());
            services.AddSingleton<IVariationWorkspace>(_ => new InMemoryVariationWorkspace());
            services.AddSingleton<IClaimWorkspace>(_ => new InMemoryClaimWorkspace());
            services.AddSingleton<IChatWorkspace>(_ => new InMemoryChatWorkspace());
            services.AddSingleton<IHandoverWorkspace>(_ => new InMemoryHandoverWorkspace());
            services.AddSingleton<IPaymentProofWorkspace>(_ => new InMemoryPaymentProofWorkspace());
            services.AddSingleton<IEvidenceMediaWorkspace>(_ => new InMemoryEvidenceMediaWorkspace());
            services.AddSingleton<ITaskExecutionWorkspace>(_ => new InMemoryTaskExecutionWorkspace());
            services.AddSingleton<IMilestoneExecutionWorkspace>(_ => new InMemoryMilestoneExecutionWorkspace());
            services.AddSingleton<IAdminGovernanceWorkspace>(_ => new InMemoryAdminGovernanceWorkspace());
            services.AddSingleton<IStaffingWorkspace>(_ => new InMemoryStaffingWorkspace());
            services.AddSingleton<IForecastWorkspace>(_ => new InMemoryForecastWorkspace());
        }

        return services;
    }
}
