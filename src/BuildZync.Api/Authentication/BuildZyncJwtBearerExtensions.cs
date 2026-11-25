using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;

namespace BuildZync.Api.Authentication;

/// <summary>
/// Opt-in API bearer validation registration. The host must supply its managed signing-key
/// provider and environment issuer, and must not map protected production routes until
/// the session/API publication and deployment gates are satisfied.
/// </summary>
public static class BuildZyncJwtBearerExtensions
{
    public static AuthenticationBuilder AddBuildZyncJwtBearerAuthentication(
        this IServiceCollection services,
        string environmentIssuer,
        IBuildZyncSigningKeyProvider signingKeyProvider)
    {
        ArgumentNullException.ThrowIfNull(signingKeyProvider);
        BuildZyncAccessTokenPolicy.ValidateIssuer(environmentIssuer);

        return services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.RequireHttpsMetadata = true;
                options.SaveToken = false;
                options.IncludeErrorDetails = false;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = BuildZyncJwtValidation.CreateParameters(
                    environmentIssuer,
                    signingKeyProvider.GetValidationKeys);
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        if (context.SecurityToken is not JsonWebToken token
                            || !BuildZyncJwtValidation.HasRequiredSessionClaims(token))
                        {
                            context.Fail("Invalid BuildZync access token.");
                            return;
                        }

                        var userId = token.Subject;
                        var familyId = token.GetClaim("sid")?.Value;
                        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(familyId))
                        {
                            context.Fail("Invalid BuildZync access token.");
                            return;
                        }

                        var stateResolver = context.HttpContext.RequestServices
                            .GetRequiredService<IActiveSessionStateResolver>();
                        var currentState = await stateResolver.ResolveAsync(
                            userId,
                            familyId,
                            context.HttpContext.RequestAborted);
                        if (currentState is null)
                        {
                            context.Fail("The BuildZync account or session is inactive.");
                            return;
                        }

                        if (currentState.AccountCategory == AccountCategories.PlatformAdmin
                            && (!token.TryGetPayloadValue<string>("amr", out var authenticationMethods)
                                || !string.Equals(authenticationMethods, "mfa", StringComparison.Ordinal)))
                        {
                            context.Fail("The Admin session has not completed server-verified MFA.");
                        }
                    }
                };
            });
    }
}
