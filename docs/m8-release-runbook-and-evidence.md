# M8 Release Readiness Evidence, Deployment & Rollback Runbook (`BZSTD-127` / `M8-12`)

**Status:** `PARTIAL — RELEASE GATE OPEN (LIVE / POLICY BLOCKERS REMAIN)`  
**Date:** 2026-11-30  
**Owner:** Dev1 (database, shared backend identity/pre-active, CI/release package) with Dev2–Dev7 & Product Owner sign-offs pending.

> This document is an evidence-backed M8 release readiness record and deployment/rollback runbook. It does **not** approve production launch or waive any remaining external-provider (`pgvector`, Google OAuth, SMTP, Cloudflare R2, LLM), policy (`OPEN_POLICY`), or cross-app UI gate.

---

## 1. Tested Commits & Working-Tree Inventory

| Repository | Branch | HEAD Commit | Local Working-Tree Modifications (Reviewed Diffs) | Latest Executed Verification |
|---|---|---|---|---|
<<<<<<< HEAD
| `buildzync-backend-dotnet` | `new-dev01` | `897bd6a` + unstaged M0-04/M8-05/M8-11 & AI FK fixes | Unstaged working-tree edits over `897bd6a`: `scripts/rehearse-m004-m805.ps1` & `rehearse-m004-m805.Tests.ps1`, `PostgresTestTargetGuard.cs`, `M811PostgresSafetyGuardTests.cs`, `M004MigrationAcceptanceTests.cs`, `M2PostgresAcceptanceGate.cs`, `M213PostgresAcceptanceGuardTests.cs`, `M2PostgresAcceptanceTests.cs`, `M102SessionPostgresAcceptanceTests.cs` (`CreateAuthorizedContextOptions` credential fix + regression), `PostgresOidcAttemptPersistenceAcceptanceTests.cs` (unique proof/cleanup isolation), `TenderAgreementAdminEndToEndAcceptanceTests.cs`, `TrilingualAiEndpoints.cs` / `ITrilingualAiStore.cs` / `TrilingualFieldAndChatAiService.cs` / `EfTrilingualAiStore.cs` (PostgreSQL canonical user/project/org/chat FK resolution), `FullSurfacePostgresE2eTests.cs` (3 visual-precheck probes), and `docs/*` | **OFFLINE VERIFIED (`2026-11-30`, `897bd6a` + unstaged edits)**: `BuildZync.sln` build `0 Warning(s), 0 Error(s)`; `Domain.Tests`: `336/336`; `Application.Tests`: `266/266`; `IntegrationTests` (offline): `604 passed, 38 skipped (live/placeholder gated), 0 failed` (`642` total). **LIVE VERIFIED (`2026-11-29` & `2026-11-30`, PG `18.7`)**: `M004` Fresh (`buildzync_m004_fresh_20261128`) `1/1` + Schema Parity (`Existing_migrated_schema_matches_model_tables_columns_and_nullability`) `1/1`; `Upgrade` (`buildzync_m004_upgrade_20261128`, `17->19`) `18/18` + `GET /health` & `/health/db` `200`; `pg_dump 18.7` (`431,483` bytes, SHA-256 `1654D621DC09C4E1E254A552B51A90ED8569EAC336F98DD595E0249EF9F63084`) & `pg_restore 18.7` (`buildzync_m805_restore_20261129`, `19` mig, `99` tables, `294` FKs, `GET /health` & `/health/db` `200`); `M102SessionPostgresAcceptanceTests` (`buildzync_m102_session_acceptance_20261125_61022a9`) `23/23`; `PostgresOidcAttemptPersistenceAcceptanceTests` (`buildzync_m1_auth_test`) `19/19`; `M2PostgresAcceptanceTests` (`buildzync_m811_m2_tender_20261129`) `5/5`; `TenderAgreementAdminEndToEndAcceptanceTests` (`buildzync_m811_reset_e2e_20261129`) `4/4`; `FullSurfacePostgresE2eTests` + `EndToEndPostgresApiTests` + `OwnerFlutter`/`ContractorWeb`/`AdminWeb` Parity (`buildzync_m811_live_e2e_20261129`) `5/5` (`0` missed routes, `0` 5xx) |
=======
| `buildzync-backend-dotnet` | `new-dev01` | `ffe525e` + local changes | Resolved merge conflict markers over `ffe525e` (`26c59c9` + `ced3ccb` Dev2 `#50` + `bbcfe0f` Dev5 `#49`): preserved Dev2 `ITrilingualAiStore`/`ITrilingualFieldAndChatAiService` DI registrations alongside `EfAgreementLifecycleService` optional DI `IActiveProjectActivationConsumer?` (`OrdinalIgnoreCase` status check), `EfPrivateInvitationStore` & `EfQuotationStore` `IsRelational()` guards, `SprintRemainingIntegrationTests`, and M8 docs | Debug & Release `BuildZync.sln`: `0 Warning(s), 0 Error(s)`; `Domain.Tests`: `336/336`; `Application.Tests`: `266/266`; `IntegrationTests` (all `566` tests across 4 partitioned filter runs, `--blame-hang-timeout 20s` on Active/complement): `197 passed / 9 skipped` + `124 passed / 14 skipped` + `140 passed / 0 skipped` + `74 passed / 11 skipped` (`0 failed`, live PG/R2-gated only); `dotnet ef migrations has-pending-model-changes`: exit `0`; `check-pgvector.Tests.ps1`: `141/141`; `check-pgvector.ps1`: `PG 18.7 / SAFE_USAGE_ONLY` (exit `2`); `rehearse-m004-m805.ps1 -Mode DryRun`: `19 migrations / DRY_RUN_ONLY`; `verify-m0-17-openapi-source.ps1` (v2.4 YAML): `PASS` |
>>>>>>> 9b581b29c19326e3e6cdc04f335f4c67dc8a37a8
| `buildzync-mobile-flutter` | `Dev1-flutter-test` | `0885890` | Clean | Clean at `0885890` (not re-executed in `2026-11-29` backend sprint; earlier baseline `473 passed`) |
| `buildzync-web-admin` | `Dev1-test` | `a4b12a8` | Clean | Clean at `a4b12a8` (not re-executed in `2026-11-29` backend sprint; earlier baseline `43 files / 132 passed`) |
| `buildzync-web-contractor` | `Dev1-test` | `eeedbd6` | Clean | Clean at `eeedbd6` (updated past earlier `4bbd338` baseline; read-only checked in `2026-11-29` sprint) |
| `buildzync-second-brain` | `docs/second-brain-initial-import` | `e6c58b1` | `Dev_log/Dev1/Dev1_*.md`, `SOURCE_OF_TRUTH.md`, `09_decisions/decision_register.md`, API v2.4 CSV/YAML (preserved) | Markdown logs and cross-repo links updated cleanly |

---

## 2. Database & Migration Baseline Summary (`M8-05` / `M0-04`)

- **Local host environment verified (`2026-11-28` / `2026-11-29`)**: PostgreSQL `18.7` (`server_version_num = 180007`), Windows service `postgresql-x64-18` `Running`, listening on `127.0.0.1:5432`, authenticated as `buildzync_app` (`CREATEDB=false`, `SUPER=false`). `pgvector` extension binaries are **absent** (`0` `vector*` files under `C:\Program Files\PostgreSQL\18`).
- **Ordered EF Core migrations (`19` total)**: `20261119093531_InitialIdentityOrganisationProject` through `20261126164701_AddM3ActivationOutboxAndConfirmationState` (`BuildZyncDbContextModelSnapshot.cs`: `99` tables, `294` foreign keys, `0` pending model changes).

### 2.1 Verified Live vs Offline Gate Matrix (`BZSTD-13` / `M0-04` & `BZSTD-120` / `M8-05`)

- **LIVE VERIFIED (`2026-11-29` & `2026-11-30`, PostgreSQL `18.7`)**:
  - **`M0-04` Fresh Acceptance & Schema Parity (`buildzync_m004_fresh_20261128`)**: `M004MigrationAcceptanceTests.Fresh_migration_schema_constraints_and_repeat_are_verified` (`1/1` passed, `19` migrations, `99` tables, `Development` `/health/db` `200 OK`) and standalone `Existing_migrated_schema_matches_model_tables_columns_and_nullability` (`1/1` passed, `294` FKs).
  - **`M0-04` / `M8-05` Upgrade Acceptance (`buildzync_m004_upgrade_20261128`)**: Upgraded historical `17`-migration baseline -> `19`; `18/18` passed (`0` failed, exit code `0`, `19` migrations, `99` tables, historical sentinel record `1`), plus live `BuildZync.Api` `GET /health` (`200`) and `GET /health/db` (`200 {"status":"healthy"}`).
  - **`M8-05` Custom-Format Backup (`buildzync_m004_upgrade_20261128` -> `C:\Projects\BuildZync-DB-Acceptance\buildzync_m805_upgrade_backup.dump`)**:
    - Tooling: `pg_dump` / `pg_restore (PostgreSQL) 18.7`, exit code `0`.
    - Archive Size: `431,483` bytes (`LastWriteTimeUtc`: `2026-11-29T16:38:13.1440522Z`).
    - Archive Full SHA-256: `1654D621DC09C4E1E254A552B51A90ED8569EAC336F98DD595E0249EF9F63084`.
    - TOC Inventory: `pg_restore --list` reported `921` TOC entries (`917` non-comment TOC entries / `932` total output lines).
  - **`M8-05` Isolated Restore Verification (`buildzync_m805_restore_20261129`)**: `pg_restore 18.7` returned exit code `0` using `--single-transaction --exit-on-error --no-owner --no-privileges`; `19` migrations restored, `99` application tables restored, `294` foreign keys verified, historical sentinel record preserved (`1`), and live `BuildZync.Api` `GET /health` (`200`) + `GET /health/db` (`200 {"status":"healthy"}`) verified.
  - **`M8-11` / Live End-to-End & Concurrency Acceptance (`2026-11-30`, PostgreSQL `18.7`)**:
    - `PostgresOidcAttemptPersistenceAcceptanceTests` (`buildzync_m1_auth_test`): `19/19` passed (`0` failed, `0` skipped).
    - `M102SessionPostgresAcceptanceTests` (`buildzync_m102_session_acceptance_20261125_61022a9`, role `buildzync_m102_test`): `23/23` passed (`0` failed, `0` skipped).
    - `M2PostgresAcceptanceTests` (`buildzync_m811_m2_tender_20261129`): `5/5` passed (`0` failed, `0` skipped).
    - `TenderAgreementAdminEndToEndAcceptanceTests` (`buildzync_m811_reset_e2e_20261129`): `4/4` passed (`0` failed, `0` skipped).
    - `FullSurfacePostgresE2eTests`, `EndToEndPostgresApiTests`, `OwnerFlutterParityPostgresE2eTests`, `ContractorWebParityPostgresE2eTests`, `AdminWebParityPostgresE2eTests` (`buildzync_m811_live_e2e_20261129`): `5/5` passed (`0` missed routes across all `478` live routes, `0` 5xx).
- **OFFLINE VERIFIED (`new-dev01`, `897bd6a` + unstaged edits)**:
  - `Domain.Tests`: `336/336`; `Application.Tests`: `266/266`; `IntegrationTests` (offline): `604` passed, `38` skipped (live/placeholder gated), `0` failed; `rehearse-m004-m805.Tests.ps1`: `57/57`; `check-pgvector.Tests.ps1`: `141/141`.
- **REMAINING NOT RUN / EXTERNAL BLOCKERS**:
  - Remote clean-PG GitHub Actions CI run (`.github/workflows/backend-ci.yml`) after committing/pushing `new-dev01`.
  - Off-machine / staging operational recovery drill & role-separation audit.
  - External providers & policies: `pgvector` extension binaries on PG `18.7` (`B13 company_ai_doc_chunks`), live Cloudflare R2 `ObjectStorageR2PresignPostgresE2eTests`, live Google OAuth interactive token issuance, live SMTP/OTP delivery, live LLM/embedding keys (`BuildZync:Ai:*`), `M5`/`M6` schema/policy proposals (`TaxPolicyApproved`, `RoundingPolicyApproved`, `MediaUploadIntents`), and live Flutter/Angular UI E2E sign-off.

---

## 3. 14-Feature AI Evaluation & Feature-Gate Matrix (`M8-09`)

| AI | Feature | Milestone | Backend / Client Owner | Production Provider / Gate State | Latest Evidence / Residual Blocker |
|---|---|---|---|---|---|
| 01 | Contractor Matchmaker | M2 | Dev1 / Dev5 | `ConfiguredHttpAdvisoryModelProvider` fails closed until `BuildZync:Ai:Endpoint` & `ApiKey` set | Offline `OwnerAdvisoryServiceTests` + `M2EndToEndHttpTests` passed; live LLM provider `NOT RUN` |
| 02 | Trilingual Scope Writer | M2 | Dev1 / Dev5 | Fails closed when unconfigured; no autopublish | Offline `ScopeDraftRulesTests` + `M2EndToEndHttpTests` passed (`Locale` forwarded); live LLM `NOT RUN` |
| 03 | Budget Sanity Check | M2 | Dev1 / Dev5 | Fails closed when unconfigured; no auto-commit | Offline `BudgetSanityRulesTests` + `M2EndToEndHttpTests` passed; `OP-01` pricing & live LLM `NOT RUN` |
| 04 | Quotation Comparator | M3 | Dev1 / Dev5 | Latest `Submitted` per invitation only; abstains when unconfigured | Offline `M3AdvisoryRulesTests` + `M3EndToEndHttpTests` passed; live LLM `NOT RUN` |
| 05 | BOQ Risk Detector | M3 | Dev1 / Dev5 | Grounded in submitted BOQ; no quote mutation | Offline `M3AdvisoryRulesTests` + `M3EndToEndHttpTests` passed; live LLM `NOT RUN` |
| 06 | Agreement Explainer | M3 | Dev1 / Dev5 | Advisory only; cannot confirm agreement | Offline `M3AdvisoryRulesTests` + `M3EndToEndHttpTests` passed; live LLM `NOT RUN` |
| 07 | Company AI Vault / RAG | M2 | Dev1 / Dev3 | `EfVaultChunkRetriever` org-scoped metadata; `B13 company_ai_doc_chunks` & `pgvector` `BLOCKED` | Offline `CompanyVaultServiceTests` + `M2EndToEndHttpTests` passed; chunking/embeddings/vector RAG `NOT RUN` |
| 08 | Personalized BOQ Drafter | M2 | Dev1 / Dev3 | Draft only behind PM review | Offline `BoqDraftRules` + `M2EndToEndHttpTests` passed; full Vault chunk RAG & live LLM `NOT RUN` |
| 09 | Trilingual Voice Daily Log Draft | M5 | Dev2 / Dev4 | `M5AiPermissionBoundary.ProductionProviderConfigured = false` (`AutoSubmitApproved = false`) | Offline `M5MediaAndAiBoundaryTests` passed; Dev2 AI endpoint + live speech/LLM provider `NOT RUN` |
| 10 | Chat Translation / Formalization | M5–M6 | Dev2 / Dev4 / Dev6 | `M5AiPermissionBoundary.ProductionProviderConfigured = false` (`AutoMessageApproved = false`) | Offline `M5MediaAndAiBoundaryTests` passed; live translation provider `NOT RUN` |
| 11 | Visual Milestone Pre-Check | M5 | Dev2 / Dev6 | `M5AiPermissionBoundary.ProductionProviderConfigured = false` (`AutoMilestoneApprovalApproved = false`) | Offline `M5MediaAndAiBoundaryTests` passed; live vision provider `NOT RUN` |
| 12 | Scope-Creep / Variation Draft | M6 | Dev2 / Dev4 / Dev6 | `FEATURE_GATED` (consent, PM review, exact-version Owner approval required) | Live UI/evaluation/gating cross-app sign-off `NOT RUN` |
| 13 | Cost-Overrun Forecast | M6 | Dev2 / Dev4 | `FEATURE_GATED` (PM-private only; no ledger edits) | Live forecast/gating cross-app sign-off `NOT RUN` |
| 14 | Schedule-Slippage Forecast | M6 | Dev2 / Dev4 | `FEATURE_GATED` (advisory drivers only; PM approves schedule changes) | Live forecast/gating cross-app sign-off `NOT RUN` |

---

## 4. Production Deployment, Backup/Restore & Rollback Runbook (`M8-05` / `M8-12`)

### 4.1 Pre-Deployment Release Gates (Fail-Closed)
1. Confirm CI workflow `.github/workflows/backend-ci.yml` passes clean `dotnet ef migrations has-pending-model-changes`, clean `dotnet ef database update` x2, and `dotnet test BuildZync.sln --no-build` on ephemeral PostgreSQL `18`.
2. Confirm configuration & secrets are injected strictly via protected environment / secret manager / machine store (never committed `appsettings*.json`):
   - `ConnectionStrings:BuildZyncDb` (least-privileged runtime role, zero `CREATEDB`/`SUPERUSER`)
   - `BuildZync:Session:Issuer` + `BuildZync:Session:SigningCertificateThumbprints` (non-empty certificate store thumbprints; never `UseDevelopmentKey` or `AllowEphemeralSigningKeyForTests` in Production)
   - `BuildZync:GoogleOidc:*` production audiences & HTTPS JWKS issuer validation
   - `BuildZync:Smtp:*` (host, port `587`, SSL enabled, credentials) + approved MFA/OTP provider
   - `BuildZync:EnableSyntheticFixtures=false` (Startup throws in `Production` if enabled)
3. Verify feature gates remain locked unless explicitly signed in `decision_register.md`:
   - `LegalSignatureApproved = false` (`D7`), `LkrMinorUnits.TaxPolicyApproved = false`, `LkrMinorUnits.RoundingPolicyApproved = false`, `M5AiPermissionBoundary.ProductionProviderConfigured = false`, `AI 12–14` feature-gated, Contractor-originated Owner link `FEATURE_GATED`.

### 4.2 Database Backup, Ordered Migration & Verification Procedure
1. **Mandatory Pre-Migration Backup (Target Environment)**:
   - Execute logical + binary backup prior to any migration step: `pg_dump -Fc -h <host> -p <port> -U <backup_role> -d <db> -f pre_deploy_<timestamp>.dump`.
   - Record current migration head read-only: `SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";`.
2. **Apply Ordered Migrations (No Startup Auto-Migration)**:
   - Note: `Program.cs` must **never** call `Database.Migrate()`. Apply explicitly from release artifact using an elevated schema-change role (separate from runtime app role):
     `dotnet ef database update --no-build --project src/BuildZync.Infrastructure --startup-project src/BuildZync.Api`
   - Run an immediate idempotent repeat and verify zero additional migrations are applied and `pending` is empty.
3. **Health & Smoke Verification**:
   - Verify `GET /health` returns HTTP `200 {"status":"healthy"}`. Confirm `GET /health/db` and `/openapi/v1.json` return HTTP `404` in `Production` (tested by `M0FoundationTests`).
   - Run read-only catalog parity check (`99` tables, `294` FKs, `19` history rows in current baseline; `CompanyAiDocChunks` absent until `B13`).

### 4.3 Rollback & Partial-Migration Recovery Runbook
1. **Partial / Failed Migration Recovery (`M004MigrationFailureException` rule)**:
   - Stop deployment immediately; **do not** delete or manually edit `__EFMigrationsHistory`, and **do not** drop/reset the database.
   - Read-only inspect `SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";` and database logs to determine the last cleanly committed migration vs failed migration.
2. **Database Restore vs Targeted `Down` Limits**:
   - **Preferred production rollback**: Restore the pre-migration `pg_dump -Fc` snapshot (`pg_restore --clean --if-exists` to isolated recovery target or coordinated maintenance cutover) and roll back the API container/binary to the matching release tag.
   - **Migration `Down()` limitations (verified from migration baseline)**:
     - Rollback to `0` (`InitialIdentityOrganisationProject.Down()`) drops `users`, `organisations`, and `projects` and is **destructive** — prohibited on any environment with live/test data without explicit data-loss sign-off.
     - Additive table/column `Down()` steps drop newly introduced tables/columns (including M1 `oidc_login_attempts`, M3 `project_activation_outbox`) and **erase data written after upgrade**.
     - `B6` (`20261120171622_AddExecutionTasksAndInspections`) restores nullable `project_instructions.task_id -> project_tasks.id` FK (`NO ACTION`); rolling back B6 drops the FK and index while preserving the nullable column.
3. **Application Rollback**:
   - Drain traffic, redeploy the previous API artifact paired with its matching DB schema snapshot, revoke compromised/stale signing keys or session families (`DELETE /v1/me/sessions` / token-version bump), and verify `/health` before re-enabling ingress.

---

## 5. Remaining Blockers & Required Sign-Off Checklist

| Gate / Blocker | Required Action / Artifact | Remaining Approvers / Owners | Current State |
|---|---|---|---|
| Clean-PG CI, `M0-04` & `M8-05` Acceptance | Local PG `18.7` `Fresh` (`buildzync_m004_fresh_20261128`), `Upgrade` (`buildzync_m004_upgrade_20261128`, `17->19`), `pg_dump` (`SHA256: 1654D621...`), and `pg_restore` (`buildzync_m805_restore_20261129`) `LIVE VERIFIED`; push safety fixes & run GitHub Actions `.github/workflows/backend-ci.yml`, `/health/db` on restored/upgrade DBs, seeded `ACTIVE` PG check, and operational recovery sign-off | Repo / DB Owner + Dev1 | `PARTIAL — LOCAL LIVE M0-04 & DUMP/RESTORE VERIFIED; CI/RESTORED-/health/db/ACTIVE/RECOVERY OPEN` |
| `pgvector` & `B13` (`M0-02`, `M0-03`, `M2-12`) | Install `pgvector` for PG 18.7, approve embedding dimensions (`1536`), map `company_ai_doc_chunks` | Product Owner + Ops/DB Owner + Dev1 + Dev2 | `BLOCKED` |
| Uniqueness Constraints (`M0-03`, `M2-03`, `M6-21`) | Rule on `UNIQUE(invite,file)` (`tender_invitation_documents`) & `UNIQUE(PO,item_code)` (`purchase_order_lines`) | Dev1 + Dev2 + Product Owner | `OPEN` |
| Shared Contract Freeze `D1–D13` (`M0-17`) | Sign off `D1–D3` (IDs/roles), `D4` (`/v1/active/modules` & `/v1/admin/modules` auth), `D5`, `D6` (LKR wire), `D7` (legal e-sign), `D9` (tenant HTTP status), `D10–D13` | Product Owner + Dev1 + Dev2 + Dev3–Dev7 | `OPEN` (`DEC-M2-CORE-2026-11-26` only covers C1–C10) |
| Live Auth / Providers (`M1`, `M2-11`, `M3-06`, `M5-14`, `M7-01`) | Configure managed JWT signing cert, non-prod Google OAuth creds/accounts, approved SMS/email MFA & OTP test recipients, live Cloudflare R2 + PostgreSQL creds for `IObjectStorageService` / `IObjectStorageProvider` unification, approved `BuildZync:Ai:*` & embedding endpoints | Ops Owner + Product Owner + Dev1 + Dev2 | `NOT RUN` / `OPEN` (`IObjectStorageService` R2/LocalDev merged from Dev2 `#47` with `3` live R2/PG tests skipped; `IObjectStorageProvider` fails closed until unified/configured) |
| Dev2 PG Wiring & Schema Proposals (`M3-08`, `M4-11`, `M5-14`, `M6-21`, `M7-10`) | Register Dev2 concrete `IActiveProjectActivationConsumer` (`EfAgreementLifecycleService` now resolves optional DI consumer); review 18-field schema proposals (`B13`, `M4-11` WBS, `M5-14` MediaUploadIntents, `M6-21` Finance constraints) and sign tax/rounding/retention policies | Dev2 + Product Owner + Dev1 | `BOUNDARIES READY` / `PROPOSALS OPEN` (`0` concrete `IActiveProjectActivationConsumer` registered in DI yet; `4` draft proposals await sign-off) |
| Cross-App Live Regression (`M1–M8`) & Release Sign-Off (`M8-12`) | Run real-session PostgreSQL + browser/device E2E checklists (`docs/m8-cross-app-handoffs-and-checklists.md`) for M1, M2 (`M2-13`), M3 (`M3-07`/`M8-06`), M5, M6, M7 (`M7-10`/`M8-08`), live AI evaluation (`M8-09`), concurrency/finance/security regression (`M8-11`) | All Dev1–Dev7 + QA / Product Owner | `NOT RUN` |
