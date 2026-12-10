# Dev1 M0 handoff notes

> 2026-11-24 reconciliation: the sections below predate the committed M1 OIDC and M0-02 environment work. Statements about missing fixtures, migration counts or pgvector are historical. Use the [current M0-17 end-to-end reference](../../buildzync-second-brain/08_team_coordination/milestones/M0-17_Shared_Contract_Freeze_End_to_End_Implementation_and_Acceptance.md) with `docs/m0-17-approval-matrix.md` for current evidence and pending decisions. No contract approval is implied; the link assumes sibling checkouts.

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
- `company_ai_doc_chunks`, the one proposed table still outside the 97-table model. pgvector is not installed.

## Dev2 boundary

Dev2 owns Active Project through Handover feature behavior and Admin governance APIs. Dev1 owns `BuildZyncDbContext`, migration order, the model snapshot, and physical schema approval.

Dev2 submits proposals through `docs/database/schema-change-submission.md`. The synthetic shape is `docs/database/examples/dev2-schema-change-example.md`. Dev2 can build feature modules against the published contracts and fixtures while Dev1 reviews a proposal. Approved schema changes are integrated by Dev1. Dev2 does not treat `DenyByDefaultPermissionHook` as an Active-project policy implementation.

## Migration evidence

Current database status on 21 November 2026:

- Runtime model, canonical snapshot, and `buildzync_m0_fresh_test`: 97 application tables.
- Public tables: 98. Applied migrations: 16. Foreign keys: 289. Check constraints: 28. Public indexes: 411, including the EF history primary-key index.
- B0 through B14, except blocked B13, were tested on `buildzync_m0_fresh_test` only. Evidence is in `docs/database/migration-baseline.md`.
- `project_instructions.task_id` and `material_requests.linked_decision_id` keep their restored `NO ACTION` foreign keys.
- `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` remain open.
- `company_ai_doc_chunks` is blocked by pgvector.
- The B6–B14 migration files are uncommitted. Hosted GitHub CI has not run for them.
- The Dev1–Dev2 develop merge is pending.
- M0-17 is not frozen.
- This schema was not applied to `buildzync_dev`, `buildzync_migration_test`, or production.
- Overall M0 is not accepted.
