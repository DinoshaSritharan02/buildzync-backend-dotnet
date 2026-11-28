using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace BuildZync.Api;

/// <summary>
/// Configures OpenAPI document generation with JWT Bearer security metadata
/// and clean request-body schemas so Swagger UI displays accurate JSON examples.
/// </summary>
internal static class BuildZyncOpenApiConfiguration
{
    private const string BearerSchemeId = "Bearer";

    internal static IServiceCollection AddBuildZyncOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[BearerSchemeId] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Name = "Authorization",
                    Description = "Paste the BuildZync JWT access token returned by /v1/auth/sign-in or /v1/auth/mfa/verify."
                };

                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                UnwrapNullableRequestBodySchema(operation);
                AttachBearerSecurityRequirementIfProtected(operation, context);
                return Task.CompletedTask;
            });
        });

        return services;
    }

    private static void UnwrapNullableRequestBodySchema(OpenApiOperation operation)
    {
        if (operation.RequestBody?.Content is null)
        {
            return;
        }

        foreach (var mediaType in operation.RequestBody.Content.Values)
        {
            if (mediaType.Schema is not OpenApiSchema schema || schema.OneOf is not { Count: 2 } oneOf)
            {
                continue;
            }

            // Minimal APIs with nullable body parameters (T? request) emit oneOf: [null, $ref],
            // causing Swagger UI to render `null` instead of the DTO example JSON.
            var hasNullBranch = oneOf.Any(static branch =>
                branch is OpenApiSchema candidate && candidate.Type == JsonSchemaType.Null);
            var nonNullBranch = oneOf.FirstOrDefault(static branch =>
                branch is not OpenApiSchema candidate || candidate.Type != JsonSchemaType.Null);

            if (hasNullBranch && nonNullBranch is not null)
            {
                mediaType.Schema = nonNullBranch;
            }
        }
    }

    private static void AttachBearerSecurityRequirementIfProtected(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var hasAuthorize = metadata.OfType<IAuthorizeData>().Any();
        var allowsAnonymous = metadata.OfType<IAllowAnonymous>().Any();

        if (!hasAuthorize || allowsAnonymous)
        {
            return;
        }

        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(BearerSchemeId, context.Document)] = []
        });
    }
}
