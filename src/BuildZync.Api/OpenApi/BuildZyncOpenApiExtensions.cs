using System.Text;
using System.Text.RegularExpressions;
using BuildZync.Api.Endpoints.ActiveProject;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi;

namespace BuildZync.Api.OpenApi;

/// <summary>
/// Configures OpenAPI v1 generation, JWT Bearer Swagger Authorize support,
/// functional module tags, and Swagger UI ergonomics without altering endpoint contracts.
/// </summary>
public static class BuildZyncOpenApiExtensions
{
    public const string BearerSchemeId = "Bearer";

    private static readonly (string Name, string Description)[] OrderedTags =
    [
        ("Platform Health", "Public application and database readiness endpoints (/health, /health/db)."),
        ("Authentication & Sessions", "Registration, email/password sign-in, OTP/MFA verification, password recovery, user profile (/v1/me), and session family revocation."),
        ("Authentication - Google OIDC", "Google OAuth / OIDC login attempts, proof exchange, and onboarding completion (/v1/auth/google/*)."),
        ("Contractor Discovery", "Public CIDA contractor directory, contractor profiles, and Owner saved shortlists."),
        ("Project Owner - Projects & Drafts", "Owner project drafts, status history, tender readiness, and project attachments."),
        ("Project Owner - Active Workspace", "PostgreSQL-backed Project Owner active workspace actions (tasks, quality, claims, payments, variations, decisions, chat, handover)."),
        ("Tender Management", "Private tender issuance, addenda, cancellations, contractor tender inbox, and clarifications."),
        ("Quotation Management", "Contractor BOQ quotation drafting/submission/revisions and Owner quote review/rejection."),
        ("Agreements & Pre-Award AI", "Quote award/selection, agreement lifecycle signing/revisions, and pre-award AI advisory endpoints."),
        ("Contractor Company & AI Vault", "Contractor company profile, portfolio, CIDA verification submissions, and Company AI Knowledge Vault."),
        ("Contractor Operations & Staff", "PostgreSQL-backed Contractor PM dashboard, clients, staff/supervisors, project finance, variations, and reports."),
        ("Site Supervisor", "PostgreSQL-backed Site Supervisor field operations, workers, attendance, and daily reports."),
        ("Admin Portal (PostgreSQL)", "PostgreSQL-backed Platform Admin user/project directory, verification review, templates, policies, categories, and audit endpoints."),
        ("Shared - File Storage", "Presigned uploads, upload completion, download grants, and development local file storage endpoints."),
        ("Shared - Active Project Workspace", "Shared PostgreSQL-backed Active Project endpoints (/v1/projects/{projectId}/* and /v1/announcements/active)."),
        ("ActiveProject-Owner", "Owner active project routes and synthetic-fixture routes."),
        ("ActiveProject-Contractor", "Contractor PM active project routes and synthetic-fixture routes."),
        ("ActiveProject-Supervisor", "Site Supervisor active project routes and synthetic-fixture routes."),
        ("ActiveProject-Shared", "Dev2 Active Project M0 skeletons (/v1/active/*) and shared synthetic-fixture routes."),
        ("AdminGovernance", "Admin governance skeleton routes (/v1/admin/modules).")
    ];

    public static IServiceCollection AddBuildZyncOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi("v1", options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "BuildZync Platform API",
                    Version = "v1",
                    Description = BuildApiOverviewDescription()
                };

                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);
                document.Components.SecuritySchemes[BearerSchemeId] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Name = "Authorization",
                    Description = "Enter your BuildZync JWT accessToken (at+jwt). Swagger UI automatically prefixes 'Bearer '."
                };

                var tags = new HashSet<OpenApiTag>();
                foreach (var (name, description) in OrderedTags)
                {
                    tags.Add(new OpenApiTag
                    {
                        Name = name,
                        Description = description
                    });
                }

                document.Tags = tags;
                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                UnwrapNullableRequestBodySchema(operation);

                var method = (context.Description.HttpMethod ?? "GET").ToUpperInvariant();
                var rawPath = "/" + (context.Description.RelativePath ?? string.Empty).TrimStart('/');
                var path = NormalizePath(rawPath);
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;

                var existingTagNames = operation.Tags?
                    .Select(t => t.Name)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Cast<string>()
                    .ToHashSet(StringComparer.Ordinal)
                    ?? [];

                var isDev2SyntheticTag = existingTagNames.Any(t =>
                    t.StartsWith("ActiveProject-", StringComparison.Ordinal) ||
                    string.Equals(t, "AdminGovernance", StringComparison.Ordinal));

                if (path.Equals("/v1/admin/modules", StringComparison.OrdinalIgnoreCase))
                {
                    operation.Tags = new HashSet<OpenApiTagReference>
                    {
                        new("AdminGovernance", context.Document)
                    };
                }
                else if (!isDev2SyntheticTag)
                {
                    var functionalTag = ResolveFunctionalTag(path);
                    operation.Tags = new HashSet<OpenApiTagReference>
                    {
                        new(functionalTag, context.Document)
                    };
                }

                var endpointName = metadata.OfType<IEndpointNameMetadata>().FirstOrDefault()?.EndpointName;
                if (string.IsNullOrWhiteSpace(operation.Summary))
                {
                    operation.Summary = BuildSummary(method, path, endpointName);
                }

                var authInfo = ClassifyAuth(method, path, metadata, existingTagNames);
                if (authInfo.RequiresJwtBearer)
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(BearerSchemeId, context.Document)] = []
                    });

                    EnsureErrorResponse(operation, "401", "Unauthorized — missing, expired, revoked, or invalid BuildZync JWT Bearer token.");
                    EnsureErrorResponse(operation, "403", "Forbidden — authenticated user role or resource scope is not permitted.");
                }

                if (authInfo.UsesSyntheticFixtureHeader)
                {
                    EnsureSyntheticHeaderParameter(operation);
                    EnsureErrorResponse(operation, "401", "Unauthorized — synthetic fixture actors are disabled or X-BuildZync-UserId header is invalid.");
                    EnsureErrorResponse(operation, "503", "Service Unavailable — synthetic fixture read client/workspace requires BuildZync:EnableSyntheticFixtures=true.");
                }

                operation.Description = BuildOperationDescription(operation.Description, method, path, authInfo);
                return Task.CompletedTask;
            });
        });

        return services;
    }

    public static WebApplication UseBuildZyncSwaggerUi(this WebApplication app)
    {
        app.MapOpenApi();

        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "BuildZync API v1");
            options.RoutePrefix = "swagger";
            options.DocumentTitle = "BuildZync Platform API — Swagger UI";
            options.EnablePersistAuthorization();
            options.EnableFilter();
            options.DisplayRequestDuration();
            options.EnableDeepLinking();
            options.EnableTryItOutByDefault();
            options.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.List);
        });

        return app;
    }

    private static string ResolveFunctionalTag(string path)
    {
        if (path is "/health" or "/health/db")
        {
            return "Platform Health";
        }

        if (path.StartsWith("/v1/auth/google", StringComparison.OrdinalIgnoreCase))
        {
            return "Authentication - Google OIDC";
        }

        if (path.StartsWith("/v1/auth", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/v1/me", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/me/", StringComparison.OrdinalIgnoreCase))
        {
            return "Authentication & Sessions";
        }

        if (path.StartsWith("/v1/public/contractors", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/owner/saved-contractors", StringComparison.OrdinalIgnoreCase))
        {
            return "Contractor Discovery";
        }

        if (path.StartsWith("/v1/agreements", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/owner/agreements", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/contractor/agreements", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/quotes/", StringComparison.OrdinalIgnoreCase) &&
            (path.EndsWith("/select", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/award", StringComparison.OrdinalIgnoreCase)) ||
            path.StartsWith("/v1/owner/ai/", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/ai/compare-quotations", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/ai/boq-risks", StringComparison.OrdinalIgnoreCase))
        {
            return "Agreements & Pre-Award AI";
        }

        if (path.Contains("/quotes", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/contractor/quotations", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/owner/quotations", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/quotations", StringComparison.OrdinalIgnoreCase))
        {
            return "Quotation Management";
        }

        if (path.StartsWith("/v1/tender-clarifications", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/owner/tenders", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/tenders", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/contractor/tenders", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/tenders", StringComparison.OrdinalIgnoreCase))
        {
            return "Tender Management";
        }

        if (path.Equals("/v1/owner/projects", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/v1/owner/projects/{projectId}", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/mark-tender-ready", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("/status-history", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/attachments", StringComparison.OrdinalIgnoreCase))
        {
            return "Project Owner - Projects & Drafts";
        }

        if (path.StartsWith("/v1/owner/projects/", StringComparison.OrdinalIgnoreCase))
        {
            return "Project Owner - Active Workspace";
        }

        if (path.StartsWith("/v1/contractor/company", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/contractor/ai-vault", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/ai-estimator/", StringComparison.OrdinalIgnoreCase))
        {
            return "Contractor Company & AI Vault";
        }

        if (path.StartsWith("/v1/supervisor/", StringComparison.OrdinalIgnoreCase))
        {
            return "Site Supervisor";
        }

        if (path.StartsWith("/v1/contractor/", StringComparison.OrdinalIgnoreCase))
        {
            return "Contractor Operations & Staff";
        }

        if (path.StartsWith("/v1/admin/", StringComparison.OrdinalIgnoreCase))
        {
            return "Admin Portal (PostgreSQL)";
        }

        if (path.StartsWith("/v1/files/", StringComparison.OrdinalIgnoreCase))
        {
            return "Shared - File Storage";
        }

        if (path.StartsWith("/v1/projects/", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/v1/announcements/active", StringComparison.OrdinalIgnoreCase))
        {
            return "Shared - Active Project Workspace";
        }

        return "Platform Health";
    }

    private static AuthClassification ClassifyAuth(
        string method,
        string path,
        IList<object> metadata,
        HashSet<string> existingTagNames)
    {
        var hasAllowAnonymous = metadata.OfType<IAllowAnonymous>().Any();
        var hasAuthorizeData = metadata.OfType<IAuthorizeData>().Any();

        if (existingTagNames.Any(t => t.StartsWith("ActiveProject-", StringComparison.Ordinal)))
        {
            if (path.StartsWith("/v1/active", StringComparison.OrdinalIgnoreCase))
            {
                return new AuthClassification(
                    RequiresJwtBearer: false,
                    UsesSyntheticFixtureHeader: false,
                    AllowedRoles: "Public (M0 Skeleton — returns 501 Not Implemented except /v1/active/modules)");
            }

            var activeRole = existingTagNames.FirstOrDefault() switch
            {
                "ActiveProject-Owner" => "ProjectOwner (Synthetic Fixture)",
                "ActiveProject-Contractor" => "ContractorPm (Synthetic Fixture)",
                "ActiveProject-Supervisor" => "SiteSupervisor (Synthetic Fixture)",
                _ => "ProjectOwner / ContractorPm / SiteSupervisor / PlatformAdmin (Synthetic Fixture)"
            };

            return new AuthClassification(
                RequiresJwtBearer: false,
                UsesSyntheticFixtureHeader: true,
                AllowedRoles: activeRole);
        }

        if (existingTagNames.Contains("AdminGovernance") ||
            path.Equals("/v1/admin/modules", StringComparison.OrdinalIgnoreCase))
        {
            if (path.Equals("/v1/admin/modules", StringComparison.OrdinalIgnoreCase))
            {
                return new AuthClassification(
                    RequiresJwtBearer: false,
                    UsesSyntheticFixtureHeader: false,
                    AllowedRoles: "Public (M0 Skeleton Metadata)");
            }

            return new AuthClassification(
                RequiresJwtBearer: true,
                UsesSyntheticFixtureHeader: true,
                AllowedRoles: "PlatformAdmin (MFA-verified JWT Bearer OR X-BuildZync-UserId when BuildZync:EnableSyntheticFixtures=true)");
        }

        if (hasAllowAnonymous || IsExplicitlyPublicRoute(path))
        {
            return new AuthClassification(
                RequiresJwtBearer: false,
                UsesSyntheticFixtureHeader: false,
                AllowedRoles: "Public (No authentication required)");
        }

        if (path.StartsWith("/v1/admin/", StringComparison.OrdinalIgnoreCase))
        {
            return new AuthClassification(
                RequiresJwtBearer: true,
                UsesSyntheticFixtureHeader: true,
                AllowedRoles: "PlatformAdmin (MFA-verified JWT Bearer; synthetic fallback only if EnableSyntheticFixtures=true)");
        }

        // Routes with .RequireAuthorization() OR manual TenderSessionActor.ResolveAsync checks
        var roleLabel = InferRoleLabel(method, path, hasAuthorizeData);
        return new AuthClassification(
            RequiresJwtBearer: true,
            UsesSyntheticFixtureHeader: false,
            AllowedRoles: roleLabel);
    }

    private static bool IsExplicitlyPublicRoute(string path) =>
        path is "/health" or "/health/db" or "/v1/public/contractors" or "/v1/public/contractors/{organisationId}"
            or "/v1/auth/session/csrf" or "/v1/auth/session/refresh"
            or "/v1/auth/contractor/register" or "/v1/auth/contractor/resend-otp"
            or "/v1/auth/owner/register" or "/v1/auth/owner/resend-otp"
            or "/v1/auth/mfa/verify" or "/v1/auth/sign-in"
            or "/v1/auth/recovery/start" or "/v1/auth/recovery/complete"
            or "/v1/auth/first-login/change-password" or "/v1/auth/supervisor-invitations/accept"
        || path.StartsWith("/v1/auth/google", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/v1/auth/supervisor-invitations/", StringComparison.OrdinalIgnoreCase);

    private static string InferRoleLabel(string method, string path, bool hasAuthorizeData)
    {
        if (path.StartsWith("/v1/owner/", StringComparison.OrdinalIgnoreCase))
        {
            return "ProjectOwner (JWT Bearer)";
        }

        if (path.StartsWith("/v1/supervisor/", StringComparison.OrdinalIgnoreCase))
        {
            return "SiteSupervisor / ContractorPm (JWT Bearer)";
        }

        if (path.StartsWith("/v1/contractor/supervisors", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/contractor/company", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/contractor/staff", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/contractor/ai-vault", StringComparison.OrdinalIgnoreCase))
        {
            return "ContractorPm (JWT Bearer)";
        }

        if (path.StartsWith("/v1/contractor/", StringComparison.OrdinalIgnoreCase))
        {
            return "ContractorPm / SiteSupervisor (JWT Bearer)";
        }

        if (path.StartsWith("/v1/agreements", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/tender-clarifications", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/quotations", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/tenders", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/v1/projects", StringComparison.OrdinalIgnoreCase))
        {
            return "ProjectOwner / ContractorPm (Project-scoped JWT Bearer)";
        }

        if (path.StartsWith("/v1/me", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/v1/auth/me", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/v1/auth/change-password", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/v1/auth/sign-out", StringComparison.OrdinalIgnoreCase))
        {
            return "Any Authenticated BuildZync User (JWT Bearer)";
        }

        return hasAuthorizeData ? "Authenticated User (JWT Bearer)" : $"{method} Authenticated User (JWT Bearer)";
    }

    private static void EnsureErrorResponse(OpenApiOperation operation, string statusCode, string description)
    {
        operation.Responses ??= new OpenApiResponses();
        if (!operation.Responses.ContainsKey(statusCode))
        {
            operation.Responses[statusCode] = new OpenApiResponse
            {
                Description = description
            };
        }
    }

    private static void EnsureSyntheticHeaderParameter(OpenApiOperation operation)
    {
        operation.Parameters ??= [];
        if (operation.Parameters.Any(p => string.Equals(p.Name, ActiveProjectReadEndpoints.SyntheticUserIdHeader, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            In = ParameterLocation.Header,
            Required = false,
            Description = "Synthetic actor GUID used ONLY when BuildZync:EnableSyntheticFixtures=true in Development/Testing.",
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Format = "uuid"
            }
        });
    }

    private static string BuildOperationDescription(
        string? existingDescription,
        string method,
        string path,
        AuthClassification authInfo)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(existingDescription))
        {
            sb.AppendLine(existingDescription.Trim());
            sb.AppendLine();
        }

        sb.AppendLine(authInfo.RequiresJwtBearer
            ? "**Authentication:** Protected — JWT Bearer (`Authorization: Bearer <accessToken>`)"
            : authInfo.UsesSyntheticFixtureHeader
                ? "**Authentication:** Synthetic Fixture Only — requires `BuildZync:EnableSyntheticFixtures=true` + `X-BuildZync-UserId` header"
                : "**Authentication:** Public (no token required)");
        sb.AppendLine($"**Allowed Roles:** {authInfo.AllowedRoles}");

        return sb.ToString().Trim();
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

    private static string BuildSummary(string method, string path, string? endpointName)
    {
        if (!string.IsNullOrWhiteSpace(endpointName))
        {
            var words = Regex.Replace(endpointName, "([a-z0-9])([A-Z])", "$1 $2");
            return words;
        }

        var cleanSegments = path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => !s.Equals("v1", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.StartsWith('{') ? $"by {s.Trim('{', '}')}" : s.Replace('-', ' '));
        return $"{method} {string.Join(' ', cleanSegments)}";
    }

    private static string NormalizePath(string path) =>
        Regex.Replace(path, @"\{([^}:]+):[^}]+\}", "{$1}");

    private static string BuildApiOverviewDescription() =>
        """
        BuildZync Construction Collaboration & Management Platform API (v1).

        ### Authentication in Swagger UI (Development)
        1. **Contractor PM / Site Supervisor (Seeded Accounts):**
           Call `POST /v1/auth/sign-in` (e.g. `kamal@lankacrest.lk` or `sunil.sup@lankacrest.lk` with `BuildZync#Dev2026!`) and copy `session.accessToken`.
        2. **Project Owner:**
           Call `POST /v1/auth/owner/register`, read the `[DEV OTP]` 6-digit code logged in the API console, call `POST /v1/auth/mfa/verify` (with `email` + `code`), and copy `accessToken` (or `session.accessToken` on subsequent `/v1/auth/sign-in` returning `MobileOwnerSessionResponse.accessToken`).
        3. **Platform Admin:**
           Call `POST /v1/auth/sign-in` (`nalin.admin@buildzync.lk` / `BuildZync#Dev2026!`) to receive `challengeId`, read the `[DEV OTP]` 6-digit code logged in the API console, call `POST /v1/auth/mfa/verify` (with `challengeId` + `code`), and copy `accessToken` from `session.accessToken`.
        4. Click the **Authorize** button above and paste the JWT token value (Swagger automatically adds the `Bearer ` prefix).

        ### Synthetic Fixture Endpoints (`ActiveProject-*` / `AdminGovernance`)
        Dev2 synthetic routes require `"BuildZync:EnableSyntheticFixtures": true` and `X-BuildZync-UserId`. With the default Development setting (`false`), those routes return `401 Unauthorized`.
        """;

    private sealed record AuthClassification(
        bool RequiresJwtBearer,
        bool UsesSyntheticFixtureHeader,
        string AllowedRoles);
}
