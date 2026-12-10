using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.AiServices;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.Quotations;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;
using BuildZync.Infrastructure.Advisory;
using BuildZync.Infrastructure.Ai.Rag;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.ActiveProject;
using BuildZync.Infrastructure.Persistence.AdminGovernance;
using BuildZync.Infrastructure.Persistence.AgreementLifecycle;
using BuildZync.Infrastructure.Persistence.AiServices;
using BuildZync.Infrastructure.Persistence.CompanyVault;
using BuildZync.Infrastructure.Persistence.OwnerAdvisory;
using BuildZync.Infrastructure.Persistence.OwnerQuoteComparison;
using BuildZync.Infrastructure.Persistence.OwnerDrafts;
using BuildZync.Infrastructure.Persistence.PrivateInvitations;
using BuildZync.Infrastructure.Persistence.Quotations;
using BuildZync.Infrastructure.Storage;
using BuildZync.Infrastructure.Workers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Infrastructure.DependencyInjection;

public static class BuildZyncPersistenceRegistration
{
    public static IServiceCollection AddBuildZyncPersistence(this IServiceCollection services, string connectionString)
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(BuildZyncDbContext)))
        {
            throw new InvalidOperationException("BuildZync persistence is already registered.");
        }

        services.AddDbContext<BuildZyncDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql => npgsql.UseVector()));
        services.AddScoped<IDraftIdGenerator, GuidDraftIdGenerator>();
        services.AddScoped<IOwnerDraftStore, EfOwnerDraftStore>();
        services.AddScoped<OwnerDraftApplicationService>();
        services.AddScoped<IPrivateInvitationIdGenerator, GuidPrivateInvitationIdGenerator>();
        services.AddScoped<IPrivateInvitationStore, EfPrivateInvitationStore>();
        services.AddSingleton<IInvitationClock, SystemInvitationClock>();
        services.AddScoped<PrivateInvitationApplicationService>();
        services.AddScoped<IQuotationIdGenerator, GuidQuotationIdGenerator>();
        services.AddScoped<IQuotationStore, EfQuotationStore>();
        services.AddScoped<QuotationApplicationService>();
        services.AddScoped<IOwnerQuoteComparisonStore, EfOwnerQuoteComparisonStore>();
        services.AddScoped<OwnerQuoteComparisonService>();
        services.AddScoped<ApprovedTenderOperations>();
        services.AddScoped<IOwnerAdvisoryStore, EfOwnerAdvisoryStore>();
        services.AddSingleton<IAdvisoryModelProvider, ConfiguredHttpAdvisoryModelProvider>();
        services.AddScoped<OwnerAdvisoryService>();
        services.AddScoped<ICompanyVaultStore, EfCompanyVaultStore>();
        services.AddScoped<EfVaultChunkStore>();
        services.AddScoped<IVaultChunkStore>(sp => sp.GetRequiredService<EfVaultChunkStore>());
        services.AddSingleton<IVaultTextExtractor, PlainTextVaultExtractor>();
        services.AddSingleton<IVaultDocumentChunker, DeterministicMarkdownChunker>();
        services.AddSingleton<IVaultEmbeddingProvider, GeminiVaultEmbeddingProvider>();
        services.AddScoped<IVaultChunkRetriever, EfVaultChunkRetriever>();
        services.AddScoped<CompanyVaultIngestionOrchestrator>();
        services.AddScoped<CompanyVaultService>();
        services.AddScoped<IRefreshSessionWorkspace, EfRefreshSessionWorkspace>();
        services.AddScoped<ISessionManagementWorkspace, EfSessionManagementWorkspace>();
        services.AddScoped<ISessionFamilyWorkspace, EfSessionFamilyWorkspace>();
        services.AddScoped<IActiveSessionStateResolver, EfActiveSessionStateResolver>();
        services.AddSingleton<ISessionIssuanceGate, ProductionSessionIssuanceGate>();
        services.AddScoped<ITrustedSessionCreationService, EfTrustedSessionCreationService>();
        services.AddSingleton<IContractorPasswordHasher, Pbkdf2ContractorPasswordHasher>();
        services.AddSingleton<OtpEmailBackgroundDispatcher>();
        services.AddSingleton<IOtpEmailBackgroundQueue>(sp => sp.GetRequiredService<OtpEmailBackgroundDispatcher>());
        services.AddHostedService(sp => sp.GetRequiredService<OtpEmailBackgroundDispatcher>());
        services.AddScoped<DevLoggingOtpNotificationSink>();
        services.AddScoped<IOtpNotificationSink>(sp => sp.GetRequiredService<DevLoggingOtpNotificationSink>());
        services.AddSingleton<IEmailDeliverabilityValidator, DnsAndApiEmailDeliverabilityValidator>();
        services.AddScoped<IContractorRegistrationWorkspace, EfContractorRegistrationWorkspace>();
        services.AddScoped<ContractorRegistrationService>();
        services.AddScoped<AccountLifecycleService>();
        services.AddScoped<EfGoogleOnboardingDirectory>();
        services.AddScoped<IOnboardingDirectory>(sp => sp.GetRequiredService<EfGoogleOnboardingDirectory>());
        services.AddScoped<EfGoogleOnboardingService>();
        services.AddSingleton<IActivationOutboxSignal, ActivationOutboxSignal>();
        services.AddScoped<IActiveProjectActivationConsumer, EfActiveProjectActivationConsumer>();
        services.AddScoped<EfAgreementLifecycleService>();
        services.AddHostedService<ProjectActivationOutboxDispatcher>();
        services.AddHostedService<NotificationOutboxDispatcher>();
        services.AddHostedService<FileDeletionWorker>();
        services.AddHostedService<InactiveAccountCleanupWorker>();
        services.AddScoped<ExpiredTenderCleanupService>();
        services.AddHostedService<ExpiredTenderCleanupWorker>();
        services.AddScoped<CidaExpiryDowngradeService>();
        services.AddHostedService<CidaExpiryDowngradeWorker>();
        services.AddSingleton<IActivationTransactionHook, NoOpActivationTransactionHook>();
        services.AddSingleton<IAdminMfaChallengeDispatcher, RedactingAdminMfaChallengeDispatcher>();

        // Production ActiveProject & AdminGovernance EF Core PostgreSQL workspaces
        services.AddScoped<IProductionActorResolver, EfProductionActorResolver>();
        services.AddScoped<IActiveProjectReadClient, EfActiveProjectReadClient>();
        services.AddScoped<ITaskPlanningReadClient, EfTaskPlanningReadClient>();
        services.AddScoped<ITaskExecutionWorkspace, EfTaskExecutionWorkspace>();
        services.AddScoped<IMilestoneExecutionWorkspace, EfMilestoneExecutionWorkspace>();
        services.AddScoped<ITaskQualityIssueWorkspace, EfTaskQualityIssueWorkspace>();
        services.AddScoped<IDailyReportWorkspace, EfDailyReportWorkspace>();
        services.AddScoped<IAttendanceWorkspace, EfAttendanceWorkspace>();
        services.AddScoped<IEvidenceMediaWorkspace, EfEvidenceMediaWorkspace>();
        services.AddScoped<IOwnerPublishedEvidenceReadClient, EfOwnerPublishedEvidenceReadClient>();
        services.AddScoped<IStaffingWorkspace, EfStaffingWorkspace>();
        services.AddScoped<IForecastWorkspace, EfForecastWorkspace>();
        services.AddScoped<IProcurementWorkspace, EfProcurementWorkspace>();
        services.AddScoped<IVariationWorkspace, EfVariationWorkspace>();
        services.AddScoped<IClaimWorkspace, EfClaimWorkspace>();
        services.AddScoped<IPaymentProofWorkspace, EfPaymentProofWorkspace>();
        services.AddScoped<IDocumentWorkspace, EfDocumentWorkspace>();
        services.AddScoped<IChatWorkspace, EfChatWorkspace>();
        services.AddScoped<IHandoverWorkspace, EfHandoverWorkspace>();
        services.AddScoped<IAdminGovernanceWorkspace, EfAdminGovernanceWorkspace>();
        services.AddScoped<ITrilingualAiStore, EfTrilingualAiStore>();
        services.AddScoped<ITrilingualFieldAndChatAiService, TrilingualFieldAndChatAiService>();
        services.AddSingleton<IObjectStorageProvider>(sp =>
        {
            var r2Options = sp.GetService<CloudflareR2Options>();
            var objectStorageService = sp.GetService<IObjectStorageService>();
            return r2Options is { IsConfigured: true } && objectStorageService is not null
                ? new CloudflareR2ObjectStorageProvider(r2Options, objectStorageService)
                : new UnconfiguredObjectStorageProvider();
        });
        return services;
    }
}
