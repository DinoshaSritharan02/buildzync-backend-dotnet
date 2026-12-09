namespace BuildZync.Contracts.Modules.Identity;

public sealed record ContractorRegisterRequest(
    string FullName,
    string Email,
    string Phone,
    string LegalName,
    string District,
    string Password,
    string? TradingName = null,
    string? BusinessRegNo = null,
    string? CidaGrade = null,
    string? HeadOfficeAddress = null);

public sealed record OwnerRegisterRequest(
    string FullName,
    string Email,
    string Password,
    string? Phone = null,
    string? District = null,
    string? PreferredLanguage = "en");

public sealed record ContractorRegisterResponse(
    bool Ok,
    bool RequiresOtp,
    string Email,
    string? UserId = null,
    string? OrganisationId = null,
    bool VerificationRequired = true,
    string? Error = null);

public sealed record ContractorResendOtpRequest(string Email);

public sealed record ContractorResendOtpResponse(bool Accepted, string Email);

public sealed record ContractorVerifyOtpRequest(
    string? Email = null,
    string? Code = null,
    string? ClientPlatform = null,
    string? ChallengeId = null,
    string? Action = null,
    bool ClientClaimsVerified = false,
    bool ReplaceOldestSession = false);

public sealed record ContractorSignInRequest(
    string Email,
    string Password,
    string? ClientPlatform = null,
    bool ClientClaimsMfaVerified = false,
    bool MfaVerified = false,
    bool ReplaceOldestSession = false);

public sealed record AdminMfaChallengeResponse(
    string ChallengeId,
    DateTimeOffset ExpiresAtUtc,
    string MaskedEmail,
    DateTimeOffset? ResendAvailableAtUtc = null,
    bool RequiresMfa = true);

public sealed record AdminSessionContextResponse(
    string UserId,
    string Email,
    string FullName,
    string Role,
    bool MfaVerified,
    int TokenVersion,
    DateTimeOffset ExpiresAtUtc,
    string AccountState,
    string AccessToken);

public sealed record PasswordRecoveryStartRequest(string Email);

public sealed record PasswordRecoveryStartResponse(bool Ok, string? Error = null);

public sealed record PasswordRecoveryVerifyRequest(
    string Email,
    string? Code,
    string? RecoveryCode = null);

public sealed record PasswordRecoveryVerifyResponse(bool Ok, string? Error = null);

public sealed record PasswordRecoveryCompleteRequest(
    string Email,
    string? Code,
    string NewPassword,
    string? RecoveryCode = null);

public sealed record PasswordRecoveryCompleteResponse(bool Ok, string? Error = null);

public sealed record FirstLoginChangePasswordRequest(
    string UserId,
    string NewPassword,
    string? ClientPlatform = null);

public sealed record StaffInvitationDetailsResponse(
    string Id,
    string OrgId,
    string OrgName,
    string InviteeName,
    string InviteeEmail,
    string InviteePhone,
    string Role,
    IReadOnlyList<string> AssignedProjectIds,
    string PackageScope,
    bool CanAttestReceipt,
    string Status,
    string InvitedByPmName,
    DateTimeOffset InvitedAt,
    DateTimeOffset ExpiresAt,
    string Token);

public sealed record AcceptStaffInvitationRequest(
    string Token,
    string? FullName,
    string? Phone,
    string Password,
    bool ActivateNow = true,
    string? ClientPlatform = null);

public sealed record GoogleOnboardingProfileDto(
    string? FullName = null,
    string? PhoneNumber = null,
    string? District = null,
    string? PreferredLanguage = null);

public sealed record GoogleCompleteOnboardingRequest(
    string OnboardingTicket,
    string? FullName = null,
    string? LegalCompanyName = null,
    string? District = null,
    string? Phone = null,
    string? Email = null,
    string? TradingName = null,
    string? BusinessRegNo = null,
    string? CidaGrade = null,
    string? HeadOfficeAddress = null,
    string? ClientPlatform = null,
    string? UserCategory = null,
    GoogleOnboardingProfileDto? Profile = null,
    string? ConsentVersion = null,
    string? Password = null);

public sealed record MobileOwnerSessionResponse(
    string UserId,
    string Email,
    string FullName,
    string? PhoneNumber,
    string? District,
    string PreferredLanguage,
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAt,
    string UserCategory,
    string? OrganisationId = null,
    string? OrganisationName = null,
    IReadOnlyList<string>? AssignedProjectIds = null);

public sealed record LinkedExternalIdentityDto(
    string Id,
    string ProviderCode,
    string? EmailAtLink,
    string LinkMethod,
    string LinkStatus,
    DateTimeOffset LinkedAt,
    DateTimeOffset? LastAuthenticatedAt);

public sealed record GoogleLinkAttemptRequest(
    string ClientPlatform,
    string? CurrentPassword = null,
    string? RecentAuthProof = null,
    string? ReturnRoute = null);

public sealed record GoogleLinkCompleteRequest(
    string AttemptId,
    string State,
    string ClientPlatform,
    GoogleProofDto Proof);

public sealed record ContractorAuthUserDto(
    string Id,
    string Email,
    string FullName,
    string Role,
    string? OrganisationId,
    string? OrganisationName,
    IReadOnlyList<string> AssignedProjectIds,
    string? UserId = null,
    string? PhoneNumber = null,
    string? District = null,
    string PreferredLanguage = "en",
    string? UserCategory = null,
    string? AvatarUrl = null);

public sealed record ContractorAuthSessionDto(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAt,
    ContractorAuthUserDto User);

public sealed record ContractorSignInResponse(
    bool Ok,
    ContractorAuthSessionDto? Session = null,
    bool RequiresOtp = false,
    bool RequiresPasswordChange = false,
    string? UserId = null,
    string? RedirectTo = null,
    string? Error = null,
    bool Activated = false);

public sealed record CreateStaffInvitationRequest(
    string FullName,
    string Email,
    string? PhoneNumber = null,
    string Role = "SiteSupervisor",
    IReadOnlyList<string>? AssignedProjectIds = null,
    string? ScopePreset = null,
    string? AvatarUrl = null);

public sealed record RevokeStaffAccessRequest(string Reason);

public sealed record ContractorSupervisorDto(
    string Id,
    string FullName,
    string Email,
    string? PhoneNumber,
    string Role,
    string Status,
    string InvitationDeliveryStatus,
    DateTimeOffset InvitedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastLoginAt,
    IReadOnlyList<string> AssignedProjectIds,
    IReadOnlyList<string> AssignedProjectNames,
    string? UserId = null,
    string? AvatarUrl = null);

public sealed record ContractorStaffAssignmentDto(
    string Id,
    string SupervisorId,
    string ProjectId,
    string ProjectName,
    DateTimeOffset AssignedAt,
    string AssignedBy,
    bool IsActive,
    IReadOnlyList<string> GrantedPermissions);

public sealed record ContractorAssignableProjectDto(
    string Id,
    string Title,
    string Code,
    string District,
    string Status);

public sealed record ContractorStaffDirectoryResponse(
    bool Ok,
    IReadOnlyList<ContractorSupervisorDto> Supervisors,
    IReadOnlyList<ContractorStaffAssignmentDto> Assignments,
    IReadOnlyList<ContractorAssignableProjectDto> AssignableProjects);

public sealed record CreateStaffInvitationResponse(
    bool Ok,
    ContractorSupervisorDto? Supervisor = null,
    IReadOnlyList<ContractorStaffAssignmentDto>? Assignments = null,
    string? Error = null,
    string? ActivationUrl = null);

public sealed record ResendStaffInvitationResponse(
    bool Ok,
    ContractorSupervisorDto? Supervisor = null,
    string? Error = null,
    string? ActivationUrl = null);
