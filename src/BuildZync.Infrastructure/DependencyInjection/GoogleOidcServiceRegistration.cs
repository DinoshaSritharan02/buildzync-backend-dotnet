using System.Security.Cryptography;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BuildZync.Infrastructure.DependencyInjection;

public static class GoogleOidcServiceRegistration
{
    public static IServiceCollection AddGoogleOidcAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var options = new GoogleOidcOptions();
        var section = configuration.GetSection(GoogleOidcOptions.SectionName);
        if (section.Exists())
        {
            var issuers = section.GetSection("AllowedIssuers").GetChildren()
                .Select(child => child.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToList();
            if (issuers.Count > 0)
            {
                options.AllowedIssuers = issuers!;
            }

            var ownerAud = section["OwnerFlutterAudience"];
            if (!string.IsNullOrWhiteSpace(ownerAud)) options.OwnerFlutterAudience = ownerAud;

            var contractorAud = section["ContractorAngularAudience"];
            if (!string.IsNullOrWhiteSpace(contractorAud)) options.ContractorAngularAudience = contractorAud;

            if (int.TryParse(section["AttemptLifetimeSeconds"], out var lifetime) && lifetime > 0)
            {
                options.AttemptLifetimeSeconds = lifetime;
            }

            if (bool.TryParse(section["EnableTestSigningKeys"], out var testKeys))
            {
                options.EnableTestSigningKeys = testKeys;
            }

            if (bool.TryParse(section["UseInMemoryAttemptStore"], out var inMem))
            {
                options.UseInMemoryAttemptStore = inMem;
            }

            var audiences = section.GetSection("AllowedAudiences").GetChildren().Select(c => c.Value).Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
            if (audiences.Count > 0)
            {
                options.AllowedAudiences = audiences!;
            }
        }

        services.AddSingleton(options);
        services.AddSingleton<IGoogleJwksSigningKeyProvider>(_ =>
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                AllowAutoRedirect = false
            };
            return new GoogleJwksSigningKeyProvider(new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(5),
                MaxResponseContentBufferSize = 1024 * 1024
            });
        });

        // Production strictly requires EF Core persistence (fail-closed, no in-memory fallback)
        if (!environment.IsDevelopment() || !options.UseInMemoryAttemptStore)
        {
            services.AddScoped<IOidcLoginAttemptStore, EfOidcLoginAttemptStore>();
        }
        else
        {
            services.AddSingleton<IOidcLoginAttemptStore, MemoryOidcLoginAttemptStore>();
        }

        services.AddScoped<IGoogleIdentityDirectory, EfGoogleIdentityDirectory>();

        services.AddSingleton<IGoogleIdTokenAuthenticator>(sp =>
        {
            var opt = sp.GetRequiredService<GoogleOidcOptions>();
            if (opt.SigningKeys != null && opt.SigningKeys.Count > 0)
            {
                return new IdentityModelGoogleIdTokenAuthenticator(opt.AllowedIssuers, opt.SigningKeys);
            }

            if ((environment.IsDevelopment() &&
                    string.Equals(
                        configuration["BuildZync:LocalDev:EnableLiveGoogleOidc"],
                        "true",
                        StringComparison.OrdinalIgnoreCase))
                || string.Equals(
                    configuration["BuildZync:GoogleOidc:EnableLiveProvider"],
                    "true",
                    StringComparison.OrdinalIgnoreCase))
            {
                return new IdentityModelGoogleIdTokenAuthenticator(
                    opt.AllowedIssuers,
                    sp.GetRequiredService<IGoogleJwksSigningKeyProvider>(),
                    opt.AllowedAudiences);
            }

            if (environment.IsDevelopment() && opt.EnableTestSigningKeys)
            {
                var rsa = RSA.Create(2048);
                return new IdentityModelGoogleIdTokenAuthenticator(opt.AllowedIssuers, [rsa]);
            }

            var assessment = GoogleOidcProductionGate.Assess(
                opt.AllowedIssuers,
                [opt.OwnerFlutterAudience ?? string.Empty, opt.ContractorAngularAudience ?? string.Empty],
                signingKeyCount: 1);
            if (assessment.ProductionAuthenticationEnabled)
            {
                return new IdentityModelGoogleIdTokenAuthenticator(
                    opt.AllowedIssuers,
                    sp.GetRequiredService<IGoogleJwksSigningKeyProvider>(),
                    opt.AllowedAudiences);
            }

            return new ClosedGoogleIdTokenAuthenticator();
        });

        services.AddScoped<GoogleIdentityBindingService>();

        return services;
    }
}

internal sealed class ClosedGoogleIdTokenAuthenticator : IGoogleIdTokenAuthenticator
{
    public GoogleIdTokenValidationResult Validate(string idToken, string expectedAudience, string expectedNonce, DateTimeOffset now) =>
        new(false, null, GoogleIdTokenFailure.InvalidSignature);
}
