using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BuildZync.Api.Endpoints.Identity;

/// <summary>
/// Contractor Project Manager registration, OTP verification resend, Google identity self-linking,
/// and Contractor staff directory/invitation endpoints.
/// </summary>
public static class ContractorAuthEndpoints
{
    public static IEndpointRouteBuilder MapContractorAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/v1/auth")
            .WithTags("Contractor - Auth");

        auth.MapPost("/contractor/register", RegisterContractor)
            .AllowAnonymous()
            .WithName("RegisterContractorAccount")
            .WithSummary("Register a Contractor PM account and pending organisation with 6-digit email OTP verification")
            .Produces<ContractorRegisterResponse>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        auth.MapPost("/contractor/resend-otp", IdentityAuthEndpointHelpers.ResendRegistrationOtp)
            .AllowAnonymous()
            .WithName("ResendContractorRegistrationOtp")
            .WithSummary("Re-issue a 6-digit verification OTP for a pending contractor registration")
            .Produces<ContractorResendOtpResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/me/linked-identities/google/attempts", CreateMyGoogleLinkAttempt)
            .RequireAuthorization()
            .WithName("CreateMyGoogleLinkAttempt")
            .WithSummary("Start a bounded Google OIDC attempt to link Google to an authenticated Owner or Contractor account")
            .Produces<GoogleAttemptReceipt>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/me/linked-identities/google/complete", CompleteMyGoogleLink)
            .RequireAuthorization()
            .WithName("CompleteMyGoogleLink")
            .WithSummary("Verify a Google proof against a bound link attempt and link issuer+subject without auto-merging")
            .Produces<LinkedExternalIdentityDto>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .Produces<ApiProblem>(StatusCodes.Status503ServiceUnavailable)
            .RequireCors("BuildZyncSessionBrowser");

        var contractorStaff = endpoints.MapGroup("/v1/contractor/supervisors")
            .WithTags("Contractor - Staff")
            .RequireAuthorization();

        contractorStaff.MapGet("", GetContractorStaffDirectory)
            .WithName("GetContractorStaffDirectory")
            .WithSummary("List site supervisors, pending invitations, and assignments for the authenticated Contractor PM")
            .Produces<ContractorStaffDirectoryResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        contractorStaff.MapPost("/invite", CreateContractorStaffInvitation)
            .WithName("CreateContractorStaffInvitation")
            .WithSummary("Register a site supervisor and dispatch an email invitation link")
            .Produces<CreateStaffInvitationResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict)
            .RequireCors("BuildZyncSessionBrowser");

        contractorStaff.MapPost("/{invitationId}/resend", ResendContractorStaffInvitation)
            .WithName("ResendContractorStaffInvitation")
            .WithSummary("Rotate token and resend a pending or expired supervisor invitation email")
            .Produces<ResendStaffInvitationResponse>(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        contractorStaff.MapPost("/{targetId}/revoke", RevokeContractorStaffAccess)
            .WithName("RevokeContractorStaffAccess")
            .WithSummary("Revoke a pending supervisor invitation or active supervisor access")
            .Produces(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .RequireCors("BuildZyncSessionBrowser");

        contractorStaff.MapPost("/{supervisorUserId}/assignments", AssignSupervisorToProjects)
            .WithName("AssignSupervisorToProjects")
            .WithSummary("Assign an active site supervisor in the organisation to one or more construction projects")
            .Produces(StatusCodes.Status200OK)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status401Unauthorized)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .RequireCors("BuildZyncSessionBrowser");

        return endpoints;
    }

    private static async Task<IResult> CreateMyGoogleLinkAttempt(
        HttpContext context,
        GoogleLinkAttemptRequest? request,
        IActiveSessionStateResolver stateResolver,
        BuildZyncDbContext db,
        IContractorPasswordHasher passwordHasher,
        GoogleOidcOptions options,
        IOidcLoginAttemptStore attemptStore,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await IdentityAuthEndpointHelpers.ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.ClientPlatform))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "ClientPlatform is required.");
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Account unavailable", "Canonical account could not be resolved.");
        }

        if (user.AccountCategory is not (AccountCategories.ProjectOwner or AccountCategories.ContractorPm))
        {
            return SessionEndpoints.Problem(StatusCodes.Status403Forbidden, "Linking forbidden", "Only Owner and Contractor PM accounts can self-link Google identity.");
        }

        var stepUpSecret = !string.IsNullOrWhiteSpace(request.CurrentPassword)
            ? request.CurrentPassword
            : request.RecentAuthProof;
        if (!string.IsNullOrWhiteSpace(stepUpSecret)
            && !string.IsNullOrWhiteSpace(user.PasswordHash)
            && !passwordHasher.VerifyPassword(stepUpSecret, user.PasswordHash))
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Step-up verification failed", "Current password verification failed.");
        }

        var requestedCategory = user.AccountCategory == AccountCategories.ContractorPm
            ? GoogleWireCategories.ContractorPm
            : GoogleWireCategories.Owner;
        var lifetime = TimeSpan.FromSeconds(options.AttemptLifetimeSeconds > 0 ? options.AttemptLifetimeSeconds : 300);
        var audience = options.ResolveAudience(request.ClientPlatform);
        if (!OidcLoginAttemptFactory.TryCreate(
                request.ClientPlatform,
                requestedCategory,
                audience,
                DateTimeOffset.UtcNow,
                lifetime,
                out var attempt,
                out var rejection))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid link attempt", rejection.ToString());
        }

        attemptStore.Add(attempt!);
        return Results.Created(
            $"/v1/me/linked-identities/google/attempts/{attempt!.AttemptId}",
            new GoogleAttemptReceipt(attempt.AttemptId, attempt.State, attempt.Nonce, attempt.ExpiresAt, OidcLoginAttemptFactory.AuthorizationUrl));
    }

    private static async Task<IResult> CompleteMyGoogleLink(
        HttpContext context,
        GoogleLinkCompleteRequest? request,
        IActiveSessionStateResolver stateResolver,
        BuildZyncDbContext db,
        IOidcLoginAttemptStore attemptStore,
        IGoogleIdTokenAuthenticator authenticator,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await IdentityAuthEndpointHelpers.ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.AttemptId) || string.IsNullOrWhiteSpace(request.State))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid link request", "AttemptId and State are required.");
        }

        var hasIdToken = !string.IsNullOrWhiteSpace(request.Proof?.IdToken);
        var hasCode = !string.IsNullOrWhiteSpace(request.Proof?.Code);
        if (request.Proof is null || (!hasIdToken && !hasCode) || (hasIdToken && hasCode))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid link request", "Provide exactly one supported proof value.");
        }

        if (hasCode)
        {
            return SessionEndpoints.Problem(StatusCodes.Status403Forbidden, "Code flow not approved", GoogleBindingRejection.CodeFlowNotApproved.ToString());
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Account unavailable", "Canonical account could not be resolved.");
        }

        if (user.AccountCategory is not (AccountCategories.ProjectOwner or AccountCategories.ContractorPm))
        {
            return SessionEndpoints.Problem(StatusCodes.Status403Forbidden, "Linking forbidden", "Only Owner and Contractor PM accounts can self-link Google identity.");
        }

        var now = DateTimeOffset.UtcNow;
        var attempt = attemptStore.Find(request.AttemptId);
        if (attempt is null || attempt.Consumed || now >= attempt.ExpiresAt)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid attempt", "Google linking attempt is missing, expired, or already used.");
        }

        if (!string.Equals(attempt.ClientPlatform, request.ClientPlatform, StringComparison.Ordinal)
            || !SecretDigest.MatchesSecretOrSha256Hex(attempt.State, request.State))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid attempt", "Google linking state or client platform mismatch.");
        }

        var validation = await authenticator.ValidateAsync(
            request.Proof.IdToken!,
            attempt.ExpectedAudience,
            attempt.Nonce,
            now,
            cancellationToken);
        if (!validation.Accepted || validation.Subject is null)
        {
            var failureStatus = validation.Failure switch
            {
                GoogleIdTokenFailure.SigningKeysUnavailable => StatusCodes.Status503ServiceUnavailable,
                GoogleIdTokenFailure.InvalidIssuer or GoogleIdTokenFailure.InvalidAudience or GoogleIdTokenFailure.Expired or GoogleIdTokenFailure.InvalidSignature or GoogleIdTokenFailure.UnsupportedAlgorithm => StatusCodes.Status401Unauthorized,
                _ => StatusCodes.Status400BadRequest
            };
            return SessionEndpoints.Problem(failureStatus, "Google proof rejected", validation.Failure.ToString());
        }

        var subject = validation.Subject;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Proof.IdToken!)));
        if (!attemptStore.TryConsumeAtomic(
                attempt.AttemptId,
                fingerprint,
                now,
                subject.Issuer,
                subject.Subject,
                subject.Email,
                subject.EmailVerified))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Replay rejected", "Google linking attempt or proof was already consumed.");
        }

        var subjectConflict = await db.Set<UserExternalIdentity>()
            .AsNoTracking()
            .AnyAsync(x => x.Issuer == subject.Issuer && x.Subject == subject.Subject, cancellationToken);
        if (subjectConflict)
        {
            return SessionEndpoints.Problem(StatusCodes.Status409Conflict, "Google identity conflict", "This Google identity is already linked.");
        }

        var userAlreadyLinked = await db.Set<UserExternalIdentity>()
            .AsNoTracking()
            .AnyAsync(x => x.UserId == user.Id && x.ProviderCode == "google" && x.LinkStatus == "Active", cancellationToken);
        if (userAlreadyLinked)
        {
            return SessionEndpoints.Problem(StatusCodes.Status409Conflict, "Google identity conflict", "An active Google identity is already linked to this account.");
        }

        var identity = new UserExternalIdentity
        {
            Id = "idn_" + Guid.NewGuid().ToString("N"),
            UserId = user.Id,
            ProviderCode = "google",
            Issuer = subject.Issuer,
            Subject = subject.Subject,
            EmailAtLink = subject.Email,
            EmailVerifiedAtLink = subject.EmailVerified,
            LinkMethod = "authenticated_link",
            LinkedByUserId = user.Id,
            LinkedAt = now,
            LastAuthenticatedAt = now,
            LinkStatus = "Active"
        };

        await db.Set<UserExternalIdentity>().AddAsync(identity, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new LinkedExternalIdentityDto(
            identity.Id,
            identity.ProviderCode,
            identity.EmailAtLink,
            identity.LinkMethod,
            identity.LinkStatus,
            identity.LinkedAt,
            identity.LastAuthenticatedAt));
    }

    private static async Task<IResult> RegisterContractor(
        HttpContext context,
        ContractorRegisterRequest? request,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Registration payload is required.");
        }

        var result = await service.RegisterAsync(
            new ContractorRegisterCommand(
                request.FullName,
                request.Email,
                request.Phone,
                request.LegalName,
                request.District,
                request.Password,
                request.TradingName,
                request.BusinessRegNo,
                request.CidaGrade,
                request.HeadOfficeAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        if (!result.Success)
        {
            var status = result.Rejection switch
            {
                ContractorRegistrationRejection.DuplicateEmail or ContractorRegistrationRejection.DuplicateBusinessRegNo =>
                    StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };

            return SessionEndpoints.Problem(
                status,
                "Contractor registration rejected",
                result.ErrorMessage ?? "Registration failed.");
        }

        return Results.Created(
            $"/v1/auth/contractor/{result.User!.Id}",
            new ContractorRegisterResponse(
                Ok: true,
                RequiresOtp: true,
                Email: result.User.Email,
                UserId: result.User.Id,
                OrganisationId: result.Organisation?.Id,
                VerificationRequired: true));
    }

    private static async Task<IResult> GetContractorStaffDirectory(
        HttpContext context,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await IdentityAuthEndpointHelpers.ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var now = DateTimeOffset.UtcNow;
        var result = await service.ListOrganisationStaffAsync(userId, cancellationToken);
        if (!result.Success)
        {
            return IdentityAuthEndpointHelpers.MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to load contractor staff.");
        }

        var projectMap = result.Projects.ToDictionary(p => p.Id, p => p, StringComparer.Ordinal);
        var userMap = result.StaffUsers.ToDictionary(u => u.Id, u => u, StringComparer.Ordinal);
        var assignmentDtos = result.Assignments
            .Select(a => new ContractorStaffAssignmentDto(
                Id: a.Id,
                SupervisorId: a.UserId,
                ProjectId: a.ProjectId,
                ProjectName: projectMap.TryGetValue(a.ProjectId, out var proj) ? proj.Title : a.ProjectId,
                AssignedAt: a.AssignedAt,
                AssignedBy: result.PmUser?.FullName ?? "Contractor PM",
                IsActive: a.IsActive,
                GrantedPermissions: new[] { "attendance", "dailyReports", "tasks", "gatePass", "siteIssues" }))
            .ToList();

        var seenUserIds = new HashSet<string>(StringComparer.Ordinal);
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var userByEmail = new Dictionary<string, User>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in result.StaffUsers)
        {
            var normalized = (u.Email ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(normalized) && !userByEmail.ContainsKey(normalized))
            {
                userByEmail[normalized] = u;
            }
        }

        var supervisors = new List<ContractorSupervisorDto>();
        foreach (var staffUser in result.StaffUsers)
        {
            var normalizedEmail = (staffUser.Email ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(normalizedEmail) && !seenEmails.Add(normalizedEmail))
            {
                continue;
            }
            seenUserIds.Add(staffUser.Id);

            var linkedInvite = result.Invitations.FirstOrDefault(i =>
                string.Equals(i.AcceptedUserId, staffUser.Id, StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(normalizedEmail)
                    && string.Equals(i.Email.Trim(), normalizedEmail, StringComparison.OrdinalIgnoreCase)));

            var userAssignments = assignmentDtos
                .Where(a => string.Equals(a.SupervisorId, staffUser.Id, StringComparison.Ordinal) && a.IsActive)
                .ToList();
            var resolvedAvatar = await IdentityAuthEndpointHelpers.ResolveAvatarDisplayUrlAsync(
                staffUser.AvatarUrl ?? linkedInvite?.AvatarUrl, context, cancellationToken);

            supervisors.Add(new ContractorSupervisorDto(
                Id: linkedInvite?.Id ?? staffUser.Id,
                FullName: staffUser.FullName,
                Email: staffUser.Email ?? string.Empty,
                PhoneNumber: staffUser.Phone,
                Role: staffUser.AccountCategory,
                Status: staffUser.AccountState == AccountStates.Active ? "Active" : "Revoked",
                InvitationDeliveryStatus: "Delivered",
                InvitedAt: linkedInvite?.CreatedAt ?? staffUser.RegisteredAt,
                ExpiresAt: linkedInvite?.ExpiresAt ?? now.AddDays(7),
                LastLoginAt: staffUser.LastLoginAt,
                AssignedProjectIds: userAssignments.Select(a => a.ProjectId).ToList(),
                AssignedProjectNames: userAssignments.Select(a => a.ProjectName).ToList(),
                UserId: staffUser.Id,
                AvatarUrl: resolvedAvatar));
        }

        foreach (var invite in result.Invitations)
        {
            if (!string.IsNullOrWhiteSpace(invite.AcceptedUserId) && seenUserIds.Contains(invite.AcceptedUserId))
            {
                continue;
            }

            var normalizedEmail = (invite.Email ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(normalizedEmail))
            {
                if (userByEmail.ContainsKey(normalizedEmail) || !seenEmails.Add(normalizedEmail))
                {
                    continue;
                }
            }

            var status = MapInvitationStatus(invite, null, now);
            if (string.Equals(status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var pendingProjectIds = StaffInvitation.ParseAssignedProjectIds(invite.AssignedProjectIdsJson).ToList();
            var pendingProjectNames = pendingProjectIds
                .Select(pid => projectMap.TryGetValue(pid, out var pr) ? pr.Title : pid)
                .ToList();

            var resolvedAvatar = await IdentityAuthEndpointHelpers.ResolveAvatarDisplayUrlAsync(
                invite.AvatarUrl, context, cancellationToken);
            supervisors.Add(new ContractorSupervisorDto(
                Id: invite.Id,
                FullName: invite.FullName,
                Email: invite.Email ?? string.Empty,
                PhoneNumber: invite.Phone,
                Role: invite.Role,
                Status: status,
                InvitationDeliveryStatus: "Delivered",
                InvitedAt: invite.CreatedAt,
                ExpiresAt: invite.ExpiresAt,
                LastLoginAt: null,
                AssignedProjectIds: pendingProjectIds,
                AssignedProjectNames: pendingProjectNames,
                UserId: null,
                AvatarUrl: resolvedAvatar));
        }

        var assignableProjects = result.Projects
            .Select(p => new ContractorAssignableProjectDto(
                Id: p.Id,
                Title: p.Title,
                Code: p.ProjectCode,
                District: p.District,
                Status: p.Status))
            .ToList();

        return Results.Ok(new ContractorStaffDirectoryResponse(
            Ok: true,
            Supervisors: supervisors,
            Assignments: assignmentDtos,
            AssignableProjects: assignableProjects));
    }

    private static async Task<IResult> CreateContractorStaffInvitation(
        HttpContext context,
        CreateStaffInvitationRequest? request,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await IdentityAuthEndpointHelpers.ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        if (request is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid request", "Supervisor registration payload is required.");
        }

        var now = DateTimeOffset.UtcNow;
        var activationBaseUrl = ResolveActivationBaseUrl(context, configuration);
        var result = await service.CreateStaffInvitationAsync(
            userId,
            request.FullName,
            request.Email,
            request.PhoneNumber,
            request.Role,
            request.AssignedProjectIds,
            activationBaseUrl,
            now,
            cancellationToken,
            request.AvatarUrl);

        if (!result.Success || result.Invitation is null)
        {
            if (result.Rejection == ContractorRegistrationRejection.DuplicateEmail)
            {
                return SessionEndpoints.Problem(StatusCodes.Status409Conflict, "Supervisor already exists", result.ErrorMessage ?? "Conflict.");
            }

            return IdentityAuthEndpointHelpers.MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to create staff invitation.");
        }

        var inv = result.Invitation;
        var projectIds = result.MatchedProjects.Count > 0
            ? result.MatchedProjects.Select(p => p.Id).ToList()
            : (request.AssignedProjectIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? new List<string>());
        var projectNames = result.MatchedProjects.Count > 0
            ? result.MatchedProjects.Select(p => p.Title).ToList()
            : projectIds;

        var resolvedAvatar = await IdentityAuthEndpointHelpers.ResolveAvatarDisplayUrlAsync(inv.AvatarUrl, context, cancellationToken);
        var dto = new ContractorSupervisorDto(
            Id: inv.Id,
            FullName: inv.FullName,
            Email: inv.Email,
            PhoneNumber: inv.Phone,
            Role: inv.Role,
            Status: "PendingInvite",
            InvitationDeliveryStatus: "Delivered",
            InvitedAt: inv.CreatedAt,
            ExpiresAt: inv.ExpiresAt,
            LastLoginAt: null,
            AssignedProjectIds: projectIds,
            AssignedProjectNames: projectNames,
            UserId: null,
            AvatarUrl: resolvedAvatar);

        return Results.Ok(new CreateStaffInvitationResponse(
            Ok: true,
            Supervisor: dto,
            Assignments: Array.Empty<ContractorStaffAssignmentDto>(),
            ActivationUrl: result.ActivationUrl));
    }

    private static async Task<IResult> ResendContractorStaffInvitation(
        HttpContext context,
        string invitationId,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await IdentityAuthEndpointHelpers.ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var now = DateTimeOffset.UtcNow;
        var activationBaseUrl = ResolveActivationBaseUrl(context, configuration);
        var result = await service.ResendStaffInvitationAsync(userId, invitationId, activationBaseUrl, now, cancellationToken);
        if (!result.Success || result.Invitation is null)
        {
            return IdentityAuthEndpointHelpers.MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to resend staff invitation.");
        }

        var inv = result.Invitation;
        var resolvedAvatar = await IdentityAuthEndpointHelpers.ResolveAvatarDisplayUrlAsync(inv.AvatarUrl, context, cancellationToken);
        var dto = new ContractorSupervisorDto(
            Id: inv.Id,
            FullName: inv.FullName,
            Email: inv.Email,
            PhoneNumber: inv.Phone,
            Role: inv.Role,
            Status: "PendingInvite",
            InvitationDeliveryStatus: "Delivered",
            InvitedAt: inv.CreatedAt,
            ExpiresAt: inv.ExpiresAt,
            LastLoginAt: null,
            AssignedProjectIds: Array.Empty<string>(),
            AssignedProjectNames: Array.Empty<string>(),
            UserId: null,
            AvatarUrl: resolvedAvatar);

        return Results.Ok(new ResendStaffInvitationResponse(
            Ok: true,
            Supervisor: dto,
            ActivationUrl: result.ActivationUrl));
    }

    private static async Task<IResult> RevokeContractorStaffAccess(
        HttpContext context,
        string targetId,
        RevokeStaffAccessRequest? request,
        IActiveSessionStateResolver stateResolver,
        ContractorRegistrationService service,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var userId = await IdentityAuthEndpointHelpers.ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (userId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var now = DateTimeOffset.UtcNow;
        var result = await service.RevokeStaffAccessAsync(userId, targetId, request?.Reason ?? string.Empty, now, cancellationToken);
        if (!result.Success)
        {
            return IdentityAuthEndpointHelpers.MapRejectionStatus(result.Rejection, result.ErrorMessage ?? "Unable to revoke staff access.");
        }

        return Results.Ok(new { ok = true });
    }

    private sealed record AssignSupervisorProjectsRequest(string[]? ProjectIds);

    private static async Task<IResult> AssignSupervisorToProjects(
        HttpContext context,
        string supervisorUserId,
        AssignSupervisorProjectsRequest? request,
        IActiveSessionStateResolver stateResolver,
        BuildZyncDbContext db,
        CancellationToken cancellationToken)
    {
        SessionEndpoints.NoStore(context.Response);
        var pmUserId = await IdentityAuthEndpointHelpers.ResolveValidatedUserIdAsync(context, stateResolver, cancellationToken);
        if (pmUserId is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status401Unauthorized, "Authentication required", "A valid BuildZync session is required.");
        }

        var pmUser = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == pmUserId, cancellationToken);
        if (pmUser is null || pmUser.AccountCategory != AccountCategories.ContractorPm || string.IsNullOrWhiteSpace(pmUser.OrganisationId))
        {
            return SessionEndpoints.Problem(StatusCodes.Status403Forbidden, "Forbidden", "Only a Contractor PM can assign supervisors to projects.");
        }

        var projectIds = (request?.ProjectIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (projectIds.Length == 0)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Project required", "Select at least one construction project to assign.");
        }

        var supervisor = await db.Users.AsNoTracking().FirstOrDefaultAsync(
            u => u.Id == supervisorUserId
                 && u.OrganisationId == pmUser.OrganisationId
                 && u.AccountCategory != AccountCategories.ContractorPm,
            cancellationToken);
        if (supervisor is null)
        {
            return SessionEndpoints.Problem(StatusCodes.Status404NotFound, "Supervisor not found", "No matching site supervisor was found in your organisation.");
        }

        if (!string.Equals(supervisor.AccountState, AccountStates.Active, StringComparison.Ordinal))
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Supervisor not active", "This supervisor account is revoked or inactive. Re-invite them to restore access.");
        }

        var validProjectIds = await db.Projects.AsNoTracking()
            .Where(p => p.AwardedContractorOrgId == pmUser.OrganisationId && projectIds.Contains(p.Id))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        if (validProjectIds.Count == 0)
        {
            return SessionEndpoints.Problem(StatusCodes.Status400BadRequest, "Invalid projects", "None of the selected projects belong to your organisation.");
        }

        var existingActiveIds = (await db.Set<StaffAssignment>().AsNoTracking()
            .Where(a => a.OrgId == pmUser.OrganisationId && a.UserId == supervisor.Id && a.IsActive && validProjectIds.Contains(a.ProjectId))
            .Select(a => a.ProjectId)
            .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        var now = DateTimeOffset.UtcNow;
        var assignedCount = 0;
        foreach (var projectId in validProjectIds)
        {
            if (existingActiveIds.Contains(projectId))
            {
                continue;
            }

            db.Set<StaffAssignment>().Add(new StaffAssignment
            {
                Id = "asg_" + Guid.NewGuid().ToString("N"),
                OrgId = pmUser.OrganisationId,
                UserId = supervisor.Id,
                ProjectId = projectId,
                AssignedRole = supervisor.AccountCategory,
                AssignedByUserId = pmUser.Id,
                IsActive = true,
                AssignedAt = now
            });
            assignedCount++;
        }

        if (assignedCount > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return Results.Ok(new { ok = true, assignedCount });
    }

    private static string ResolveActivationBaseUrl(HttpContext context, IConfiguration configuration)
    {
        var configured = configuration["BuildZync:ContractorWebOrigin"]?.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.TrimEnd('/');
        }

        var origin = context.Request.Headers.Origin.FirstOrDefault()?.Trim();
        if (!string.IsNullOrWhiteSpace(origin) && Uri.TryCreate(origin, UriKind.Absolute, out _))
        {
            return origin.TrimEnd('/');
        }

        return "http://localhost:4200";
    }

    private static string MapInvitationStatus(
        StaffInvitation invite,
        User? linkedUser,
        DateTimeOffset now)
    {
        if (string.Equals(invite.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
        {
            return "Revoked";
        }

        if (string.Equals(invite.Status, "Accepted", StringComparison.OrdinalIgnoreCase))
        {
            return linkedUser is not null && linkedUser.AccountState != AccountStates.Active
                ? "Revoked"
                : "Active";
        }

        return invite.ExpiresAt <= now ? "Expired" : "PendingInvite";
    }
}
