# Schema blocker register

## Current status — 21 November 2026

The runtime model, canonical snapshot, and `buildzync_m0_fresh_test` each have 97 application tables. Sixteen migrations are applied on that disposable database. Foreign keys: 289. Check constraints: 28. Public indexes: 411, including the EF history primary-key index. Evidence is in `migration-baseline.md`.

B13 remains blocked. The two uniqueness aliases below remain open. Tax, rounding, retention, legal evidence, and activation remain `OPEN_POLICY`. Dev2 integration and the M0-17 contract freeze are pending. The B6–B14 files are uncommitted, and hosted GitHub CI has not run for them. The chain was not applied to `buildzync_dev`, `buildzync_migration_test`, or production. Overall M0 is not accepted.

The approved `ON DELETE NO ACTION` default still stands. A missing delete action is not a blocker. The register rows below are the current blocker states, not the 20 November pre-B6 list.

| Item | Status | Why it remains open |
|---|---|---|
| `company_ai_doc_chunks` | BLOCKED_PGVECTOR | `embedding vector(1536)` needs pgvector. It is not installed and was not created. |
| `contractor_reviews` ratings | Mapped optional | The dictionary gives a 1–5 check and does not say `NOT NULL`. Nullability was not invented as required. |
| `tender_invitation_documents` uniqueness | OPEN | B5 `20261120055005_AddTenderQuotationsAndAgreements` omitted `UNIQUE(invite,file)`. Neither alias is a physical column, and section 7.2 does not list the constraint. Duplicate invitation/file rows are not prevented. Do not guess a replacement index. |
| `purchase_order_lines` uniqueness | Index not created | The note says `UNIQUE(PO,item_code)` and does not name `purchase_order_id`. |
| `daily_site_reports` alias | Resolved by section 7.2 | The physical unique index is mapped. |
| `ai_feature_configs` uniqueness | MIGRATED | B12 `20261121023148_AddAiJobOutputs` creates `UNIQUE(org_id, feature_code)` and partial `UNIQUE(feature_code) WHERE org_id IS NULL`. The unfiltered `feature_code` unique was not reintroduced. |
| `ai_model_versions` tenant unique | MIGRATED | B14 `20261121023814_AddOptionalModelLineage` creates `UNIQUE(org_id, model_key, model_version)` and partial `UNIQUE(model_key, model_version) WHERE org_id IS NULL`. One active Deployed model remains rollout policy and is not an index. |
| Tax, rounding, retention, legal evidence, activation | OPEN_POLICY | Storage columns are mapped. No tax, purge, or activation rule was added. |
| Dev2 feature behavior | Not this task | Dev2 still owns Active-to-Handover and Admin API behavior. This run mapped persistence only. |
| `DEFERRED-FK-B4-PROJECT-INSTRUCTIONS-TASK` | RESTORED | B6 `20261120171622_AddExecutionTasksAndInspections` adds nullable `project_instructions.task_id → project_tasks.id` with `ON DELETE NO ACTION`. Down drops that foreign key and `IX_project_instructions_task_id` and leaves the nullable column. |
