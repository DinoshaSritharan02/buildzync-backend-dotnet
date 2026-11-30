# Cross-Team Handoffs, API Compatibility & Evaluation Package (Dev1 Sprint)

Generated/Updated: 2026-11-29  
Scope: Cross-repository contract compatibility audit and concrete handoff specs without altering Dev2–Dev7 source files.

---

## 1. Cross-Repository API Compatibility & Handoffs (`M1-09`, `M1-10`, `M2-13`, `M3-07`, `M8-06`, `M8-08`)

### A. Owner Mobile (`buildzync-mobile-flutter`) — Dev5
- **Auth (`auth_remote_data_source.dart` -> Dev1 Identity)**:
  - Verified routes implemented on backend: `GET /v1/auth/google/config`, `POST /v1/auth/google/attempts`, `POST /v1/auth/google/exchange`, `POST /v1/auth/google/onboarding/complete`, `POST /v1/auth/sign-in`, `POST /v1/auth/owner/register`, `POST /v1/auth/owner/resend-otp`, `POST /v1/auth/mfa/verify`, `POST /v1/auth/recovery/start`, `POST /v1/auth/recovery/complete`, `POST /v1/auth/session/refresh`, `POST /v1/auth/sign-out`.
  - Verified profile route parity: `GET /v1/me` and `PATCH /v1/me` map `ContractorAuthUserDto` (`Id`, `Email`, `FullName`, `Role`, `PhoneNumber`, `District`, `PreferredLanguage`, `UserCategory`).
  - **Live Blocker**: `BuildZync:GoogleOidc:*` production credentials/OAuth client IDs and SMTP OTP delivery remain unconfigured; local `EnableLiveGoogleOidc` gate stays off unless explicitly enabled in `Development`.
- **Pre-Active Tender & Agreement (`tender_repository_impl.dart`, `quotation_repository_impl.dart`, `agreement_repository_impl.dart`)**:
  - Verified routes exist on backend: `/v1/owner/projects`, `/v1/owner/projects/{projectId}/tenders`, `/v1/owner/quotations/{quotationId}`, `/v1/owner/projects/{projectId}/ai/compare-quotations`, `/v1/owner/quotations/{quotationId}/ai/boq-risks`, `/v1/agreements/{agreementId}`, `/v1/owner/agreements/{agreementId}/sign`, `/v1/owner/agreements/{agreementId}/ai/explain`.
  - **Check Required by Dev5**: Confirm client treats `POST /v1/owner/projects/{projectId}/tenders/{tenderId}/quotes/{quotationId}/select` (and `/award`) as pre-active until dual `sign` completes (`isProjectActivated: true`). Verify exact DTO field alignment against `AgreementLifecycleEndpoints` (`agreedContractSumMinorUnits`, `expectedVersion`, `expectedFingerprint`, `If-Match` header).

### B. Contractor Web (`buildzync-web-contractor`) — Dev3 / Dev4
- **Auth & Session (`auth.service.ts`, `session.service.ts`)**:
  - Verified browser CSRF + cookie flow: `GET /v1/auth/session/csrf` sets `buildzync_csrf`, `POST /v1/auth/session/refresh` and `POST /v1/auth/sign-out` accept cookie + `X-CSRF-Token` + CORS `BuildZyncSessionBrowser`.
- **Company AI Vault (`http-ai-vault.repository.ts`)**:
  - Verified backend route coverage on `ContractorCompanyEndpoints`: `GET/PUT/POST /v1/contractor/company/ai-vault`, `GET/POST /v1/contractor/company/ai-vault/documents`, `DELETE /v1/contractor/company/ai-vault/documents/{documentId}`, `POST /v1/contractor/company/ai-vault/query` PLUS `M2CoreEndpoints` `/v1/contractor/ai-vault/*` and `AdvisoryAndVaultEndpoints` `/v1/contractor/vault/*`.
  - **Dev3 Handoff Note**: `CompanyVaultIngestionOrchestrator` + `PlainTextVaultExtractor` + `DeterministicMarkdownChunker` are ready offline for plain-text/CSV/markdown docs; binary PDF/OCR extraction and `vector(1536)` RAG stay gated until `pgvector` + `B13` approval.
- **Agreements (`agreements.service.ts`)**:
  - Verified `GET /v1/agreements/{id}`, `POST /v1/contractor/agreements/{id}/sign`, `POST /v1/contractor/agreements/{id}/return` exist cleanly.

### C. Admin Web (`buildzync-web-admin`) — Dev7
- **Admin Auth & MFA (`http-admin-auth.adapter.ts`)**:
  - Verified `ADMIN_API_ENDPOINTS`: check whether Admin Web calls `/v1/auth/sign-in` + `/v1/auth/mfa/verify` OR `/v1/auth/admin/sign-in` + `/v1/auth/admin/mfa/verify`. Both paths enforce mandatory server-side MFA (`AdminAuthEndpoints` & `IdentityAuthEndpointHelpers`) and reject client-supplied `mfaVerified` / `clientClaimsVerified` flags (`403 Forbidden`).
  - **Admin Verification & Audit (`http-verification.repository.ts`, `http-audit.repository.ts`)**:
    - Verified single route ownership: `AdminVerificationAndAuditEndpoints` owns `/v1/admin/audit-logs` and `/v1/admin/audit-logs/{auditEventId}` (`AdminGovernanceOperationalEndpoints` owns `/v1/admin/audit`).
    - Verified `AdminVerificationAndAuditEndpoints.UpdateVerificationChecklist` checks `expectedRowVersion` / `If-Match`.

---

## 2. Dev2 Active Project Consumer Handoff (`M3-08` / `BZSTD-57`)

1. **Contract**: `BuildZync.Application.Abstractions.ProjectActivationEventContractV1` + `IActiveProjectActivationConsumer`.
2. **Entry Point & DI Wiring**: Register Dev2 handler as `services.AddScoped<IActiveProjectActivationConsumer, ...>()` in `BuildZyncPersistenceRegistration`; `EfAgreementLifecycleService.TryConsumeActivationEventAsync(string eventId, CancellationToken)` automatically passes the DI-registered `IActiveProjectActivationConsumer?` into `ConsumeActivationEventAsync(...)`.
3. **Guarantees**:
   - Validates `SchemaVersion == 1` and exact match between `PayloadJson` and outbox columns (`EventId`, `ProjectId`, `AgreementId`, `AgreementVersion`, `QuotationId`, `QuotationVersion`).
   - Verifies `Project.Status` equals `Active` (case-insensitive, supporting both `"Active"` and seeded `"ACTIVE"`) before invoking consumer.
   - Invokes `consumer.HandleProjectActivatedAsync(...)` **at most once** inside the relational transaction; if `consumer` returns `Accepted == false` or throws, transaction rolls back and `PublishedAt` stays `null`.
   - Duplicate calls for an already-consumed `EventId` return `AlreadyConsumed = true`, increment `DeliveryAttempts`, and do **not** re-invoke `consumer`.
   - Use `ProjectActivationEventContractV1.TryMapProjectGuid(projectId, out var guid)` to map `prj_<32hex>` -> `Guid`.

---

## 3. Manual Cross-App & Live-Only Acceptance Checklist (`M8-06`, `M8-08`)

1. **M8-06 Live Tender-to-ACTIVE (`Dev1 + Dev3 + Dev5 + DBA`)**:
   - PostgreSQL `18.7` `M0-04` Fresh (`buildzync_m004_fresh_20261128`), `M0-04` Upgrade (`buildzync_m004_upgrade_20261128`), and `M8-05` backup/restore (`buildzync_m805_restore_20261129`, SHA-256 `1654D621DC09C4E1E254A552B51A90ED8569EAC336F98DD595E0249EF9F63084`) are `LIVE VERIFIED` locally (remaining M0-04/M8-05 gates tracked in `docs/m8-release-runbook-and-evidence.md`).
   - Provision/designate an isolated PostgreSQL `18.7` M2/M3 test DB (`buildzync_migration_test` or a separately approved disposable target).
   - Enable `BuildZync:GoogleOidc` non-prod client IDs & signing certs.
   - Verify Owner Google login -> Project Draft (ETag) -> Competitive Invite (2–3 Verified firms) -> Contractor Accept & BOQ v1 Submit -> Owner Comparison -> Select -> Contractor Return -> Owner Revise v2 -> Separate Contractor & Owner Confirm -> `Project.Status == ACTIVE` + single Outbox row.
2. **M8-08 Live Admin Governance (`Dev1 + Dev2 + Dev7 + DBA`)**:
   - Configure `BuildZync:Smtp:*` and Admin seed credentials.
   - Verify Admin `sign-in` -> real MFA OTP delivery -> `mfa/verify` HttpOnly cookie + CSRF -> dashboard metadata (zero wage/vault/commercial prices) -> verification checklist/decision -> user suspend/reactivate -> immutable `/v1/admin/audit-logs` trace without secret/MFA code leakage -> sign-out family revocation + `/v1/auth/session/refresh` `401`.
3. **Recommended Next Live DB Group for `M8-11` (`Dev1 + DBA`)**:
   - Authorize and execute `M102SessionPostgresAcceptanceTests` and `PostgresOidcAttemptPersistenceAcceptanceTests` against an isolated migrated PG `18.7` target first (validates live session/refresh concurrency, family replay revocation, and OIDC single-winner locks without R2 or Google OAuth credentials), followed by `M2PostgresAcceptanceTests` and `ObjectStorageR2PresignPostgresE2eTests`.
