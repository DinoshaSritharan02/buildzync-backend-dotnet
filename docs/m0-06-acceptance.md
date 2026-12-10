# M0-06 identity, session, OIDC and Admin MFA interface evidence

This note records source-backed evidence for Jira BZSTD-15 / M0-06. It does not mark the issue Done, freeze Shared API v2.4, accept M0-17, or accept M1 Google login, token issuance, or Admin MFA delivery.

Authoritative planning line: BuildZync 9 Milestones Final v1.0, task M0-06. Shared Backend Architecture v1.0 and Shared API v2.4 remain design references. Authentication, permissions, and status-transition contracts remain the local Second Brain references. Where those documents name production OAuth, PKCE, redirect allowlists, token lifetimes, or MFA delivery, this checkout does not implement them.

## VERIFIED

- `BuildZync.Application/Identity/AuthenticationFoundation.cs` defines `IGoogleOidcClient`, `IAdminMfaVerifier`, `IBuildZyncSessionBoundary`, and `IPermissionHook`.
- `BuildZyncApplicationRegistration.AddBuildZyncApplication` registers `UnconfiguredGoogleOidcClient`, `UnconfiguredAdminMfaVerifier`, `UnconfiguredSessionBoundary`, and `DenyByDefaultPermissionHook`. A second registration throws. The registration does not add a type whose name contains `Fake`.
- Unconfigured Google attempt and callback results do not start an attempt and do not return a session token. `GoogleAttemptResult.Maturity` is `OPEN_POLICY`.
- Unconfigured Admin MFA rejects a client-supplied verification flag and still returns `MfaFailure.NotConfigured` when a code matches. `AdminSessionGate` does not establish a privileged session from that result.
- `SessionRules` distinguishes token-version mismatch, revocation, and expiry. `UnconfiguredSessionBoundary.Inspect` returns `SessionFailure.NotConfigured` and does not report an active session.
- `DenyByDefaultPermissionHook` denies Platform Admin without `MfaVerified`, a client-supplied role, a different organisation, another user id, and same-organisation project access.
- `IdentityUniqueness` keeps issuer plus subject separate from email. `EmailAloneMergesAccounts` and `ExternalSubjectIsCanonicalUserId` are false. `TenancyBoundary.GoogleSignInCreatesSiteSupervisor`, `OrganisationMembershipGrantsProjectAccess`, and `AccountStateIsCompanyVerification` are false.
- `SyntheticDevelopmentFixtures.ContractMaturity` is `PROVISIONAL`. `SyntheticFixtureEnvironment` throws when synthetic fixtures are enabled on a Production host. `AddDev2SyntheticActiveFixtures` does not register `IActiveProjectReadClient` for Production.
- `ApiProblem.ContractMaturity` is `PROVISIONAL`.

## PARTIAL

- Account category and account state exist as required strings on `User`. There is no M0 interface that maps those strings onto an approved inactive-account transition. Dev2 `PlatformRoleScopePolicy` denies a suspended governance actor. That policy is not the M0 authentication session issuer.
- Dev2 `GET /v1/active/modules` and `GET /v1/admin/modules` return HTTP 200 module metadata. The other mapped `/v1/active` and `/v1/admin` skeleton routes return HTTP 501. None of these routes call `RequireAuthorization`. They are anonymous skeletons and a cross-cutting security blocker, not production authorization or tenant APIs.

## NOT_RUN

- PostgreSQL was not contacted. No migration was generated, replayed, or applied. No live end-to-end authentication or tenant enforcement was run.
- No Google JWKS, authorization-code, PKCE, redirect, or durable attempt store was executed.
- No access token, refresh token, or Admin MFA secret was issued.

## BLOCKED / OPEN_POLICY

- OIDC redirect, PKCE, state, nonce, and token lifetime remain `OPEN_POLICY` inside the unconfigured adapters.
- Cookie versus bearer transport and session lifetime remain `OPEN_POLICY`.
- API v2.4 monetary `currency` and project activation status names are not frozen by these authentication tests.
- M0-17 cross-team contract freeze is not done.
- Real Google login, session issuance, and Admin MFA delivery belong to later M1 work. The separate `feature/dev1-m1` worktree holds that uncommitted work and was not copied here.

## M1-owned, not this evidence

Durable OIDC attempt persistence, production Google token validation, refresh rotation, Admin MFA enrollment, and live authentication endpoints are outside M0-06.
