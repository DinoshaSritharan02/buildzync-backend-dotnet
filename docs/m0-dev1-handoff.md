# Dev1 M0 handoff notes

These notes describe the current backend foundation. They do not freeze a contract and they do not complete M0-17.

## Ready for review

- One API host and one `BuildZyncDbContext`.
- `GET /health` for process health.
- Development-only `GET /health/db`.
- Provisional `ApiProblem` (`application/problem+json`, machine code, trace id).
- `DESIGN_PROPOSED` `MoneyWire.MinorUnits` integer string. Null means unpriced.
- Auth interfaces that do not issue tokens: `IGoogleOidcClient`, `IAdminMfaVerifier`, `IBuildZyncSessionBoundary`, `IPermissionHook`.
- OIDC callback, state, nonce, and PKCE remain `OPEN_POLICY`. The unconfigured callback does not create a session.
- An invitation, quotation, or one-sided agreement does not activate a project. Both-party confirmation still does not activate while legal evidence is `OPEN_POLICY`.
- Synthetic fixtures `fx-owner` and `fx-admin` with `MfaVerified` false. They are not registered in production DI.

## Not ready

- Google OIDC, JWT, cookie or bearer behavior, Admin MFA recovery, and live permission decisions.
- An ACTIVE project fixture and typed API v2.4 payloads. Those belong to the shared M0-17 task.
- The remaining 69 proposed tables.

## Dev2 boundary

Dev2 owns Active Project through Handover feature behavior and Admin governance APIs. Dev1 owns `BuildZyncDbContext`, migration order, the model snapshot, and physical schema approval.

Dev2 submits proposals through `docs/database/schema-change-submission.md`. The synthetic shape is `docs/database/examples/dev2-schema-change-example.md`. Dev2 can build feature modules against the published contracts and fixtures while Dev1 reviews a proposal. Approved schema changes are integrated by Dev1. Dev2 does not treat `DenyByDefaultPermissionHook` as an Active-project policy implementation.

## Migration evidence

The B0/B1 chain, B2 `20261120024608_AddPortfolioItemsAndServiceCategories`, B3 `20261120041754_AddStaffAndSavedContractors`, early file migration `20261120042551_AddFileAssetsAndFileDeletionJobs`, B4 `20261120050449_AddProjectAccessAndHistory`, and B5 `20261120055005_AddTenderQuotationsAndAgreements` were tested on `buildzync_m0_fresh_test`. Evidence is in `docs/database/migration-baseline.md`. Ninety-seven of 98 proposed tables are in the in-memory EF model. The snapshot and disposable database contain 29 tables. `project_instructions.task_id` is present and nullable. Its foreign key to `project_tasks` remains deferred under `DEFERRED-FK-B4-PROJECT-INSTRUCTIONS-TASK` because `project_tasks` is not in B5. `UNIQUE(invite,file)` remains open. The other mapped tables are not migrated. The other 10 B11 tables are not migrated. `company_ai_doc_chunks` is blocked by pgvector. M0-17 is not complete.
