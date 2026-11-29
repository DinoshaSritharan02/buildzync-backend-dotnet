
using System.Reflection;
using BuildZync.Api;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Api.Endpoints.AdminGovernance;
using BuildZync.Api.Endpoints.AiServices;
using BuildZync.Api.Endpoints.Identity;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Identity.Sessions;
using Microsoft.AspNetCore.Authentication;
using BuildZync.Api.Authentication;
using BuildZync.Infrastructure.Identity;
using BuildZync.Application.DependencyInjection;
using BuildZync.Infrastructure.DependencyInjection;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.Seeding;
using Microsoft.Extensions.DependencyInjection.Extensions;

var builder = WebApplication.CreateBuilder(args);

// OpenAPI document generation
builder.Services.AddBuildZyncOpenApi();

// Use managed machine-store signing keys when configured. If neither issuer nor key set
// is supplied, protected routes receive a fail-closed authentication scheme. Partial
// configuration is a startup error so a deployment cannot silently weaken validation.
var configuredSessionIssuer = builder.Configuration["BuildZync:Session:Issuer"];
var configuredSigningThumbprints = builder.Configuration.GetSection("BuildZync:Session:SigningCertificateThumbprints").Get<string[]>() ?? [];
var isDirectApiHost = string.Equals(Assembly.GetEntryAssembly()?.GetName().Name, "BuildZync.Api", StringComparison.Ordinal);
var localDevIssuer = builder.Configuration["BuildZync:LocalDev:SessionIssuer"];
var localDevKeyPem = builder.Configuration["BuildZync:LocalDev:SigningKeyPem"];
var localDevGateApproved = builder.Environment.IsDevelopment()
    && isDirectApiHost
    && !string.IsNullOrWhiteSpace(localDevIssuer)
    && !string.IsNullOrWhiteSpace(localDevKeyPem)
    && builder.Configuration.GetValue<bool>("BuildZync:LocalDev:EnableSessionIssuance");
var configuredUseDevelopmentKey = builder.Configuration.GetValue("BuildZync:Session:UseDevelopmentKey", false);
var allowEphemeralForTests = builder.Configuration.GetValue("BuildZync:Session:AllowEphemeralSigningKeyForTests", false);

if (string.IsNullOrWhiteSpace(configuredSessionIssuer)
    && configuredSigningThumbprints.Length == 0
    && !configuredUseDevelopmentKey
    && !localDevGateApproved)
{
    builder.Services.AddAuthentication("BuildZyncUnavailable")
        .AddScheme<AuthenticationSchemeOptions, UnavailableSessionAuthenticationHandler>("BuildZyncUnavailable", _ => { });
}
else if (configuredSigningThumbprints.Length > 0)
{
    if (string.IsNullOrWhiteSpace(configuredSessionIssuer))
    {
        throw new InvalidOperationException("BuildZync session issuer and managed signing certificates must be configured together.");
    }

    BuildZyncAccessTokenPolicy.ValidateIssuer(configuredSessionIssuer);
    var signingKeys = new CertificateStoreBuildZyncSigningKeyProvider(configuredSigningThumbprints);
    builder.Services.AddSingleton<IBuildZyncSigningKeyProvider>(signingKeys);
    builder.Services.AddBuildZyncJwtBearerAuthentication(configuredSessionIssuer, signingKeys);
    builder.Services.AddSingleton(sp => new BuildZyncAccessTokenIssuer(
        configuredSessionIssuer,
        signingKeys,
        sp.GetService<ISessionIssuanceGate>()));
}
else if (configuredUseDevelopmentKey
    && !string.IsNullOrWhiteSpace(configuredSessionIssuer)
    && (builder.Environment.IsDevelopment() || allowEphemeralForTests))
{
    BuildZyncAccessTokenPolicy.ValidateIssuer(configuredSessionIssuer);
    var signingKeys = new DevelopmentBuildZyncSigningKeyProvider();
    builder.Services.AddSingleton<IBuildZyncSigningKeyProvider>(signingKeys);
    builder.Services.AddBuildZyncJwtBearerAuthentication(configuredSessionIssuer, signingKeys);
    builder.Services.AddSingleton(sp => new BuildZyncAccessTokenIssuer(
        configuredSessionIssuer,
        signingKeys,
        sp.GetService<ISessionIssuanceGate>()));
}
else if (localDevGateApproved)
{
    BuildZyncAccessTokenPolicy.ValidateIssuer(localDevIssuer!);
    var devSigningKeys = new DevelopmentUserSecretsSigningKeyProvider(localDevKeyPem!);
    var devGate = new DevelopmentConfiguredSessionIssuanceGate(true);
    builder.Services.AddSingleton<IBuildZyncSigningKeyProvider>(devSigningKeys);
    builder.Services.AddSingleton<ISessionIssuanceGate>(devGate);
    builder.Services.AddBuildZyncJwtBearerAuthentication(localDevIssuer!, devSigningKeys);
    builder.Services.AddSingleton(new BuildZyncAccessTokenIssuer(localDevIssuer!, devSigningKeys, devGate));
}
else
{
    throw new InvalidOperationException("BuildZync session issuer and managed signing certificates must be configured together.");
}
builder.Services.AddAuthorization();

var sessionOrigins = builder.Configuration.GetSection("BuildZync:Session:AllowedOrigins").Get<string[]>() ?? [];
var sessionSameSite = builder.Configuration["BuildZync:Session:SameSite"]?.Trim();
if (!string.IsNullOrEmpty(sessionSameSite)
    && !new[] { "Lax", "Strict", "None" }.Contains(sessionSameSite, StringComparer.OrdinalIgnoreCase))
{
    throw new InvalidOperationException("BuildZync:Session:SameSite must be Strict, Lax, or None.");
}

builder.Services.AddCors(options => options.AddPolicy("BuildZyncSessionBrowser", policy =>
{
    if (sessionOrigins.Length > 0) policy.WithOrigins(sessionOrigins);
    policy.AllowCredentials().WithMethods("GET", "POST", "PATCH", "PUT", "DELETE", "OPTIONS")
        .WithHeaders("Authorization", "Content-Type", "X-CSRF-Token", "If-Match")
        .WithExposedHeaders("ETag");
}));

// BuildZync application and database
builder.Services.AddBuildZyncApplication();

builder.Services.AddGoogleOidcAuthentication(
    builder.Configuration,
    builder.Environment);

builder.Services.AddBuildZyncPersistence(
    BuildZyncConnection.Require(
        builder.Configuration.GetConnectionString(
            BuildZyncConnection.Name)));

if (localDevGateApproved)
{
    builder.Services.Replace(ServiceDescriptor.Singleton<ISessionIssuanceGate>(_ => new DevelopmentConfiguredSessionIssuanceGate(true)));
}
else if ((configuredSigningThumbprints.Length > 0 || configuredUseDevelopmentKey)
    && !string.IsNullOrWhiteSpace(configuredSessionIssuer))
{
    var enableIssuance = builder.Configuration.GetValue("BuildZync:Session:EnableIssuance", true);
    builder.Services.AddSingleton<ISessionIssuanceGate>(new ConfiguredSessionIssuanceGate(enableIssuance));
}

// Existing Dev2 features
builder.Services.AddDev2ActiveAndAdminSkeletons();

// Synthetic fixtures: disabled in Production
var enableSyntheticFixtures =
    builder.Configuration.GetValue(
        "BuildZync:EnableSyntheticFixtures",
        false);

builder.Services.AddDev2SyntheticActiveFixtures(
    builder.Environment,
    enableSyntheticFixtures);

var app = builder.Build();

await DevelopmentAdminSeeder.SeedIfConfiguredAsync(
    app.Services,
    app.Environment,
    builder.Configuration,
    isDirectApiHost);

await BuildZyncPlatformSeeder.SeedIfDevelopmentAsync(
    app.Services,
    app.Environment,
    isDirectApiHost);

// OpenAPI + Swagger UI: Development only
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint(
            "/openapi/v1.json",
            "BuildZync API v1");

        options.RoutePrefix = "swagger";
        options.EnablePersistAuthorization();
    });
}

// Existing endpoints
app.MapBuildZyncHealth();
app.MapGoogleAuthEndpoints();
app.MapSharedIdentityAuthEndpoints();
app.MapContractorAuthEndpoints();
app.MapProjectOwnerAuthEndpoints();
app.MapAdminAuthEndpoints();
app.MapSiteSupervisorAuthEndpoints();
app.MapBuildZyncSessionEndpoints();
app.MapApprovedM2Handlers();
app.MapM2CoreEndpoints();
app.MapContractorCompanyEndpoints();
app.MapContractorOperationsEndpoints();
app.MapOwnerWorkspaceEndpoints();
app.MapAgreementLifecycleEndpoints();
app.MapAdminVerificationAndAuditEndpoints();
app.MapAdminPlatformDirectoryEndpoints();
app.MapActiveProjectSkeletonEndpoints();
app.MapActiveProjectReadEndpoints();
app.MapActiveProjectTaskEndpoints();
app.MapActiveProjectQualityLifecycleEndpoints();
app.MapActiveProjectDailyReportEndpoints();
app.MapActiveProjectDocumentEndpoints();
app.MapActiveProjectAttendanceEndpoints();
app.MapActiveProjectProcurementEndpoints();
app.MapActiveProjectVariationEndpoints();
app.MapActiveProjectClaimEndpoints();
app.MapActiveProjectChatEndpoints();
app.MapActiveProjectHandoverEndpoints();
app.MapActiveProjectPaymentProofEndpoints();
app.MapActiveProjectAnnouncementEndpoints();
app.MapActiveProjectEvidenceEndpoints();
app.MapActiveProjectWorkforceEndpoints();
app.MapActiveProjectTaskExecutionEndpoints();
app.MapActiveProjectStaffingEndpoints();
app.MapActiveProjectCompletionEndpoints();
app.MapActiveProjectNotificationEndpoints();
app.MapActiveProjectForecastEndpoints();
app.MapAdminGovernanceSkeletonEndpoints();
app.MapAdminGovernanceOperationalEndpoints();
app.MapM2TenderExtendedEndpoints();
app.MapAdvisoryAndVaultEndpoints();

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.Run();

public partial class Program;
