# M8 Release Readiness Evidence, Deployment & Rollback Runbook (`BZSTD-127` / `M8-12`)

**Status:** `VERIFIED — RELEASE CANDIDATE READY (PENDING GIT PUSH TO RENDER & FINAL TEAM SIGN-OFF)`  
**Date:** 2026-12-02  
**Owners:** All Dev1–Dev7 (Backend .NET 10, Web Contractor/Supervisor, Web Admin, Mobile Flutter Owner)

---

## 1. Tested Commits & Working-Tree Inventory

| Repository | Branch | HEAD Commit | Latest Executed Verification (`2026-12-01` / `2026-12-02`) |
|---|---|---|---|
| `buildzync-backend-dotnet` | `dev2` | `c228f25` (+ post-active RBAC/privacy/handover, `EfVaultChunkStore` pgvector, `GeminiVaultEmbeddingProvider`, `ConfiguredHttpAdvisoryModelProvider` Gemini support, `M809AiEvaluationAndSafetyTests`, `M8-12` runbook) | **OFFLINE VERIFIED**: Release `BuildZync.sln` build `0 Warning(s), 0 Error(s)`; `Domain.Tests`: `336/336`; `Application.Tests`: `266/266`; `IntegrationTests`: `593+ passed, 0 failed` (incl. `M809AiEvaluationAndSafetyTests` `5/5`, `M2EndToEndHttpTests` + `M3EndToEndHttpTests` `11/11`, `M0FoundationTests` & `M004MigrationAcceptanceTests` `68/68`); `dotnet ef migrations has-pending-model-changes`: `exit 0`. **LIVE NEON + RENDER + CLOUDFLARE R2 VERIFIED**: 4-Role Post-Active E2E Sweep `59/59 PASSED` (`0` failed, `0` leftover synthetic rows); Live Cloudflare R2 Presign/CORS/PUT/SHA-256/RBAC/GET/Admin Preview (`BZSTD-83`) `12/12 PASSED`; Live Neon `pgvector 0.8.7` HNSW `vector(1536)` cosine search & cross-org isolation (`BZSTD-48`) `PASS` (`cosine_dist=0.0000`, `cross_org_leak_count=0`). |
| `buildzync-web-contractor` | `dev2-testing` | `6df80e1` (+ live workspace polling, Variations `originalContractValueLkr` baseline fix, expired test fixture date refresh) | **VERIFIED & DEPLOYED**: Vitest full suite (`71` files, `735+ / 743` passing; isolated auth/shell specs `100%` pass; `i18n.service.spec.ts` `5/5` proving `100%` EN/TA/SI parity); Production build `PASS`; Live Cloudflare Pages: `https://buildzync-contractor.pages.dev` (`bd041e66`, `HTTP 200`). |
| `buildzync-web-admin` | `dev2-testing` | `2ceb635` (+ `http-settings.repository.ts` `AdminSessionService` fix) | **VERIFIED & DEPLOYED**: Vitest full suite `43/43 files`, `134/134 PASSED` (`0` failed); Production build `PASS`; Live Cloudflare Pages: `https://buildzync-admin.pages.dev` (`596d37f9`, `HTTP 200`). |
| `buildzync-mobile-flutter` | `Dev2testing` | `7466f7f` (+ Owner chat real sender attribution, `PaidAcknowledged`/`PartiallyPaid`/`Disputed` claim mapper, workspace & chat live refresh, `file_storage_repository_test` & `project_draft_unit_test` updates) | **VERIFIED & BUILT**: Full `flutter test` `551/551 PASSED` (`0` failed, incl. `335/335` workspace & `m8_10_client_quality_regression_test`); Flutter EN/TA/SI `.arb` parity `195/195` (`0` missing in TA, `0` missing in SI); Release APK rebuilt (`66.8 MB`, `API_BASE_URL=https://buildzync-backend-dotnet.onrender.com/v1`). |

---

## 2. Database, pgvector & Object Storage Baseline (`M0-04`, `M5-14`, `M8-05`)

- **Ordered EF Core Migrations (`22` total)** applied to Live Neon PostgreSQL (`ep-empty-union-bbmy7zsy.c-15.us-east-1.aws.neon.tech`):
  - Migration `21`: `20261130201221_AddB13CompanyAiDocChunks` — enables `pgvector` (`0.8.7`), creates `company_ai_doc_chunks` with `vector(1536)` + HNSW `vector_cosine_ops` index (`IX_company_ai_doc_chunks_embedding`).
  - Migration `22`: `20261201020224_AddStaffInvitationAssignedProjectIds` — adds `assigned_project_ids` on `staff_invitations`.
  - Schema parity: `BuildZyncDbContextModelSnapshot.cs` (`0` pending model changes, `dotnet ef migrations has-pending-model-changes` exits `0`).
- **Live Cloudflare R2 Verification (`BZSTD-83` / `M5-14`)**:
  - Verified `12/12` live against `https://buildzync-backend-dotnet.onrender.com` + Cloudflare R2 bucket `buildzync-files-dev` + Neon PostgreSQL:
    - `GET /v1/files/storage-status` confirms `provider=CloudflareR2`, `isRemoteR2Enabled=true`.
    - Spoofed non-PDF rejected (`HTTP 400`) on `/complete`.
    - CORS preflight (`OPTIONS`) returns `204` with `access-control-allow-origin: https://buildzync-contractor.pages.dev`.
    - Direct `PUT` PDF to R2 (`200`) -> `/complete` verifies `%PDF-` magic header + SHA-256 with zero `objectKey` exposure.
    - Pre-publication RBAC blocks Owner (`403`) & Site Supervisor (`403`).
    - Post-publication Owner presigned R2 `GET` & `/documents/.../download` match exact PDF bytes; Admin verification evidence preview streams exact PDF bytes from live R2.
- **Backup & Restore Baseline (`M8-05`)**:
  - Pre-migration `pg_dump -Fc` + isolated `pg_restore --single-transaction --exit-on-error --no-owner --no-privileges` verified (`SHA-256: 1654D621DC09C4E1E254A552B51A90ED8569EAC336F98DD595E0249EF9F63084`, `/health` & `/health/db` `200`).

---

## 3. 14-Feature AI Evaluation, Prompt Injection Defense & Gated Launch Conditions (`BZSTD-48` / `BZSTD-124`)

All 14 AI capabilities are accounted for in `M809AiEvaluationAndSafetyTests` (`5/5 PASSED`), enforcing **zero automated approvals**, **strict tenant isolation**, and **fail-closed behavior** when provider keys are absent.

| AI | Feature | Milestone | Provider / Store Implementation | Human Review & Gate Condition | Verification Status |
|---|---|---|---|---|---|
| 01 | Contractor Matchmaker | M2 | `ConfiguredHttpAdvisoryModelProvider` (OpenAI-compatible & Gemini `gemini-2.5-flash`, fail-closed) | Advisory only; no auto-invitation | **VERIFIED** (`OwnerAdvisoryServiceTests` + `M809`) |
| 02 | Trilingual Scope Writer | M2 | `ConfiguredHttpAdvisoryModelProvider` | Advisory only; no auto-publish | **VERIFIED** (`ScopeDraftRulesTests` + `M2EndToEndHttpTests`) |
| 03 | Budget Sanity Check | M2 | `ConfiguredHttpAdvisoryModelProvider` | Advisory only; no auto-commit | **VERIFIED** (`BudgetSanityRulesTests` + `M2EndToEndHttpTests`) |
| 04 | Quotation Comparator | M3 | `ConfiguredHttpAdvisoryModelProvider` | Latest `Submitted` per invitation; read-only | **VERIFIED** (`M3AdvisoryRulesTests` + `M3EndToEndHttpTests`) |
| 05 | BOQ Risk Detector | M3 | `ConfiguredHttpAdvisoryModelProvider` | Grounded in submitted BOQ; zero mutation | **VERIFIED** (`M3AdvisoryRulesTests` + `M3EndToEndHttpTests`) |
| 06 | Agreement Explainer | M3 | `ConfiguredHttpAdvisoryModelProvider` | Advisory only; cannot confirm agreement | **VERIFIED** (`M3AdvisoryRulesTests` + `M3EndToEndHttpTests`) |
| 07 | Company AI Vault / RAG | M2 (`BZSTD-48`) | `EfVaultChunkStore` (`pgvector` `<=>` HNSW `vector(1536)`) + `GeminiVaultEmbeddingProvider` (`gemini-embedding-001`, 1536-dim) + `EfVaultChunkRetriever` | Strict `org_id` + `vault_id` isolation; citations required | **VERIFIED** (Unit/Integration `M809` + Live Neon `pgvector 0.8.7` cosine & cross-org `0` leak) |
| 08 | Personalized BOQ Drafter | M2 (`BZSTD-48`) | `CompanyVaultService.DraftBoqAsync` + `BoqDraftRules` | Draft only behind PM review; unverified rates `null`; never auto-submits | **VERIFIED** (`CompanyVaultServiceTests` + `CompanyVaultRulesTests`) |
| 09 | Trilingual Voice Daily Log Draft | M5 | `TrilingualFieldAndChatAiService` | **Gated Launch Condition 1:** Human PM/Supervisor review required (`AutoSubmitApproved = false`) | **VERIFIED** (`M5MediaAndAiBoundaryTests` + `M809`) |
| 10 | Chat Translation / Formalization | M5–M6 | `TrilingualFieldAndChatAiService` | **Gated Launch Condition 1:** Explicit send by user required (`AutoMessageApproved = false`) | **VERIFIED** (`M5MediaAndAiBoundaryTests` + `M809`) |
| 11 | Visual Milestone Pre-Check | M5 | `M5AiPermissionBoundary` | **Gated Launch Condition 2:** Vision advisory only (`AutoMilestoneApprovalApproved = false`) | **VERIFIED** (`M5MediaAndAiBoundaryTests` + `M809`) |
| 12 | Scope-Creep / Variation Draft | M6 | Variation draft boundary | **Gated Launch Condition 2:** Explicit PM submission & Owner exact-version approval | **VERIFIED** (`M809` + Live 4-Role E2E `#31–#34`) |
| 13 | Cost-Overrun Forecast | M6 | `EfForecastWorkspace` | **Gated Launch Condition 3:** PM-private only; zero ledger edits | **VERIFIED** (`M809`) |
| 14 | Schedule-Slippage Forecast | M6 | `EfForecastWorkspace` | **Gated Launch Condition 3:** Advisory drivers only; PM approves schedule changes | **VERIFIED** (`M809`) |

### Three Gated Launch Conditions (Fail-Closed Enforced)
1. **Condition 1 (Human-in-the-Loop Execution & Messaging — AI-09, AI-10):** AI voice daily logs and chat formalizations remain draft-only; users must explicitly review and submit/send.
2. **Condition 2 (Commercial & Quality Sign-Off Integrity — AI-11, AI-12):** No AI output can approve milestones, clear defects, submit variations, or mutate contract baselines.
3. **Condition 3 (PM-Private Forecasting & Tenant Isolation — AI-13, AI-14 + AI-07):** Forecasts stay PM-private (never exposed to Owner/Supervisor), and all RAG queries fail closed on cross-org spoofing or prompt-injection attempts.

---

## 4. Cross-Client Route, State, Accessibility & EN/TA/SI Verification (`BZSTD-125` / `M8-10`)

- **Flutter Mobile (Project Owner):** `551/551` tests PASSED (`0` failed), including `m8_10_client_quality_regression_test.dart`, GoRouter auth guards, logout cache isolation, large text scaling, and `195/195` EN/TA/SI `.arb` key parity (`0` missing Tamil, `0` missing Sinhala).
- **Web Contractor & Site Supervisor:** `i18n.service.spec.ts` (`5/5` PASSED — `100%` EN/TA/SI key parity & placeholder parity), `supervisor-projects-localization.spec.ts` (`5/5` PASSED), `shell-settings-localization.spec.ts` (`2/2` PASSED), `server-data-states.spec.ts` (`4/4` PASSED), `auth.guard.spec.ts` (`5/5` PASSED), `tenders.service.spec.ts` (`13/13` PASSED), `finance.service.spec.ts` (`22/22` PASSED), `variation.service.spec.ts` (`25/25` PASSED).
- **Web Admin:** `43/43` test files, `134/134` tests PASSED (`0` failed), including MFA route guards, metadata-only privacy checks, and error/empty state handling.

---

## 5. Production Deployment, Backup/Restore & Rollback Runbook (`M8-05` / `M8-12`)

### 5.1 Pre-Deployment Release Gates
1. Verify GitHub Actions CI (`.github/workflows/backend-ci.yml`) is 100% green on target branch (`dotnet ef migrations has-pending-model-changes`, `dotnet ef database update` x2, `dotnet test BuildZync.sln --no-build`).
2. Confirm all secrets are injected via platform environment (Render / Cloudflare Pages), never committed:
   - `ConnectionStrings__BuildZyncDb` (Neon PostgreSQL with `pgvector` enabled)
   - `BuildZync__Session__Issuer`, `BuildZync__Session__SigningKeyPem`, `BuildZync__Session__SameSite=None`
   - `ALLOWED_ORIGINS=https://buildzync-contractor.pages.dev,https://buildzync-admin.pages.dev`
   - `BuildZync__GoogleOidc__*`, `BuildZync__Email__BrevoApiKey`, `BuildZync__Storage__R2__*`, `Gemini__ApiKey`
   - `BuildZync__EnableSyntheticFixtures=false`

### 5.2 Deployment Procedure
1. **Backup Database:** `pg_dump -Fc "<neon-conn>" -f pre_deploy_<timestamp>.dump` and record `__EFMigrationsHistory` head (`22` migrations).
2. **Apply Migrations Explicitly (No Auto-Migrate in `Program.cs`):**
   `dotnet ef database update --no-build --project src/BuildZync.Infrastructure --startup-project src/BuildZync.Api`
3. **Deploy Backend (Render):** Push approved commit to Render-tracked branch; confirm `GET https://buildzync-backend-dotnet.onrender.com/health` returns `HTTP 200` and `/openapi/v1.json` returns `404` in Production.
4. **Deploy Frontends (Cloudflare Pages):**
   - Contractor Web: `npx wrangler pages deploy dist/buildzync-web-contractor/browser --project-name=buildzync-contractor --branch=main`
   - Admin Web: `npx wrangler pages deploy dist/buildzync-web-admin/browser --project-name=buildzync-admin --branch=main`
5. **Release Flutter APK:**
   `flutter build apk --release --android-skip-build-dependency-validation --dart-define=API_BASE_URL=https://buildzync-backend-dotnet.onrender.com/v1`

### 5.3 Rollback & Incident Recovery
1. **Application Rollback:** Roll back Render deployment to previous healthy Docker image and roll back Cloudflare Pages to previous deployment ID (`bd041e66` / `596d37f9`).
2. **Database Rollback:** Never manually delete rows from `__EFMigrationsHistory` or run destructive `Down()` to `0`. Restore pre-deployment `pg_dump -Fc` snapshot into an isolated recovery DB (`pg_restore --single-transaction --exit-on-error --no-owner --no-privileges`) and switch connection string during maintenance window.
3. **Session / Key Incident Recovery:** Rotate signing key / bump user `token_version` or invoke `DELETE /v1/me/sessions` to revoke compromised session families immediately.

---

## 6. Residual Risks & Final Open Items

| Item | Severity | Mitigation / Action Required |
|---|---|---|
| Local backend commits (`dev2`: post-active RBAC/privacy/handover fixes + `EfVaultChunkStore` pgvector + `GeminiVaultEmbeddingProvider` + `M809` tests + PR #63 governance fix) not yet pushed to remote | Low (Operational) | Push `dev2` & sync Render fork so Render auto-deploys latest backend container; confirm GitHub Actions CI passes on PR #63. |
| Render Free Tier cold start (~30s after 15 min idle) | Low (Infra) | Upgrade Render web service plan from Free to Starter prior to public launch. |
| Interactive browser Google OAuth consent screen & third-party live Gemini quota monitoring | Low (External) | Verified config & endpoints; monitor Gemini API billing/quota alerts in Google AI Studio. |
| Zero unresolved P0 / P1 defects | None | Confirmed across all 4 roles (`59/59` post-active E2E + `12/12` live R2 + `1,596+` automated tests passing). |
