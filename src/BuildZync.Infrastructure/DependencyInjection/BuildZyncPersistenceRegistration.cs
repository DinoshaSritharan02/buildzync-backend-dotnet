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
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.AgreementLifecycle;
using BuildZync.Infrastructure.Persistence.CompanyVault;
using BuildZync.Infrastructure.Persistence.OwnerAdvisory;
using BuildZync.Infrastructure.Persistence.OwnerQuoteComparison;
using BuildZync.Infrastructure.Persistence.OwnerDrafts;
using BuildZync.Infrastructure.Persistence.PrivateInvitations;
using BuildZync.Infrastructure.Persistence.Quotations;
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

        services.AddDbContext<BuildZyncDbContext>(options => options.UseNpgsql(connectionString));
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
        services.AddScoped<M2ApprovedOperations>();
        services.AddScoped<IOwnerAdvisoryStore, EfOwnerAdvisoryStore>();
        services.AddSingleton<IAdvisoryModelProvider, ConfiguredHttpAdvisoryModelProvider>();
        services.AddScoped<OwnerAdvisoryService>();
        services.AddScoped<ICompanyVaultStore, EfCompanyVaultStore>();
        services.AddScoped<IVaultChunkRetriever, EfVaultChunkRetriever>();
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
        services.AddScoped<IOtpNotificationSink, DevLoggingOtpNotificationSink>();
        services.AddScoped<IContractorRegistrationWorkspace, EfContractorRegistrationWorkspace>();
        services.AddScoped<ContractorRegistrationService>();
        services.AddScoped<EfGoogleOnboardingDirectory>();
        services.AddScoped<IOnboardingDirectory>(sp => sp.GetRequiredService<EfGoogleOnboardingDirectory>());
        services.AddScoped<EfGoogleOnboardingService>();
        services.AddScoped<EfAgreementLifecycleService>();
        services.AddSingleton<IActivationTransactionHook, NoOpActivationTransactionHook>();
        services.AddSingleton<IAdminMfaChallengeDispatcher, RedactingAdminMfaChallengeDispatcher>();
        return services;
    }
}
