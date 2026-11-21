# B3–B14 migration readiness review

## Current status — 21 November 2026

The runtime model, canonical snapshot, and `buildzync_m0_fresh_test` each have 97 application tables and 16 applied migrations. B6 through B14, except blocked B13, were generated and cycle-tested on that disposable database only. They were not applied to `buildzync_dev`, `buildzync_migration_test`, or production. Evidence is in `migration-baseline.md`.

B6 restored `project_instructions.task_id → project_tasks.id` with `ON DELETE NO ACTION`. B12 and B14 use the corrected unique indexes. B13 `company_ai_doc_chunks` remains blocked by pgvector. `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` remain unresolved. The Dev1–Dev2 develop merge is pending. M0-17 is not frozen. The new migration files are uncommitted, and hosted GitHub CI has not run for them. Overall M0 is not accepted.

The text below is the 20 November 2026 planning review, followed by the same-day B3–B5 execution notes. Readiness labels such as `READY_FOR_APPROVAL`, `NEEDS_SOURCE_CORRECTION`, and “not generated” describe that review. They are not the current migration state. Snapshot counts of 10, 15, 20, and 29 tables in that text are historical.

Historical execution notes from 20 November 2026: B3 `20261120041754_AddStaffAndSavedContractors` and early file migration `20261120042551_AddFileAssetsAndFileDeletionJobs` were generated from isolated 13-table and 15-table models and tested on `buildzync_m0_fresh_test`. B4 `20261120050449_AddProjectAccessAndHistory` was generated from an isolated 20-table model. B5 `20261120055005_AddTenderQuotationsAndAgreements` was generated from an isolated 29-table model. At the end of that day the snapshot had 29 tables, the instruction foreign key was still deferred, and `UNIQUE(invite,file)` was omitted because the aliases do not name physical columns.

Facts below come from Database/ER v3.2, the current EF manifest `v32-model-manifest.json`, the entity configurations, and the B0–B2 migration files. Recommendations and risk labels are marked as such. They do not change the approved `ON DELETE NO ACTION` default in `decisions/2026-11-20-fk-delete-default.md`.

## 1. Executive review

### Baseline

| Item | Fact |
|---|---|
| Branch | `dev1` |
| Runtime model | 97 application tables, 1,169 mapped columns, 289 foreign keys |
| Dictionary | 98 tables, 1,180 columns, 292 foreign keys |
| Difference | T47 `company_ai_doc_chunks`: 11 columns and 3 foreign keys are not mapped |
| Snapshot | 10 application tables. SHA-256 `4BDE2592E03F8CA7C30AEE4BDA0322F7958E7096A5697AAECC635C7096A62D0D` |
| Migrated | B0 `20261119093531_InitialIdentityOrganisationProject`, B1 `20261119144426_AddIdentityAuthenticationFoundation`, B2 `20261120024608_AddPortfolioItemsAndServiceCategories` |
| Disposable evidence already recorded | `buildzync_m0_fresh_test` at B2: 10 application tables, 14 foreign keys, 4 checks, 31 indexes, 3 history rows. This review did not reconnect or change that database. |
| Tests this review | `dotnet test BuildZync.sln` exit 0: Domain 5, Application 6, Integration 10. These tests do not execute B3–B14. |

B0–B2 hashes were unchanged at the start of this review:

| File | SHA-256 |
|---|---|
| B0 migration | `079F9D8D9D14043CC2170C3EB38BA9CB27667D5AE45500855E1FF47FCE90BF65` |
| B0 designer | `ACF1865B0D30CC141897C963A2EFEF2A05546C9D426D0678D3ACCD611D77130D` |
| B1 migration | `A8E2E0E7671A168900B8D6F764F4EB8E84B09B72396464A4F7C8DFBA8124CA04` |
| B1 designer | `D13A139B305CA7BFF21BE42EB0DD9F1F128032A16FED2CCA7BF208A133784C17` |
| B2 migration | `1E9BDB1B569A8C688DB9B2C8387A9E427497E8F02DADE43B350949AE6B20A2B8` |
| B2 designer | `C68C18CD67FEB82833D2BCC29FD646B73350DFA7A3C796BF89D6CA889B3664E2` |

Historical review note: on 20 November 2026 this review found an opening in `migration-proposal.md` that still described only B0/B1. The 21 November reconciliation replaced that current-status opening. This paragraph does not describe the proposal file after that reconciliation.

### Remaining scope

B3–B14 contain 88 dictionary tables. 87 are mapped. T47 is not. Planned batch sizes match the manifest: 3, 5, 9, 11, 7, 9, 15, 6, 12, 7, 1, 3.

Every mapped table has `id varchar(64)` as its primary key and an `IEntityTypeConfiguration` under `src/BuildZync.Infrastructure/Persistence/Configurations/`. No configuration file is missing. No B3–B14 configuration changes a B0/B1/B2 table. Expected future operations are create-table operations plus the foreign keys those new tables own. A later slice may add a foreign key to a table created earlier when a relationship points forward. That is an `AddForeignKey` on an existing empty table, not a column rewrite.

### Why the printed batch order is not a generation order

Fifteen mapped foreign keys point from an earlier batch number to a later batch number. Two of them are `NOT NULL`, so the parent table must exist before the child migration:

- B6 `task_evidence.file_asset_id` → B11 `file_assets`
- B8 `decision_options.decision_item_id` → B9 `owner_decision_items`

The other thirteen are nullable. They still cannot be left in a scoped model whose target entity is excluded. `HasOne<T>()` pulls `T` into the model. Deleting the later configuration file, which was enough for B2, is not enough here: EF would convention-map an incomplete parent. A temporary generation copy must either include the whole dependency closure or remove that relationship declaration in the temporary copy only.

`file_assets` and `file_deletion_jobs` depend only on B0, but they are currently inside B11. `file_assets` is the parent of the required evidence foreign key and of `document_revisions.file_asset_id`, `ai_model_versions.artifact_file_id`, and many nullable file references. Recommendation: generate those two tables before B4. That is a slicing recommendation. It does not add tables or change columns.

No mapped foreign key targets `company_ai_doc_chunks`. B14 does not depend on B13. B13 depends on `company_ai_vaults` and `company_ai_knowledge_docs`, which are in B11, and on pgvector.

### Critical blockers

1. B13 cannot be mapped, generated, or executed until `vector(1536)` is representable and the extension is approved. Do not substitute another type.
2. Numeric batch order would generate an incomplete or oversized model. Approve slices by dependency closure, not by the B3–B14 labels alone.
3. `ai_feature_configs` has an extra unfiltered unique index on `feature_code`. Section 7.2 asks for `UNIQUE(org_id, feature_code)` plus a partial unique on `feature_code` where `org_id` is null. The extra index would reject tenant overrides. Remove it in the model before B12 generation. This review does not edit the configuration.
4. `ai_model_versions` has only the partial unique `(model_key, model_version) WHERE org_id IS NULL`. The dictionary also requires `UNIQUE(org_id, model_key, model_version)` for non-null tenants. Add that index before B14 generation.
5. `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` do not name physical columns unambiguously. They stay unmapped. They do not block creating the tables. They do block claiming those uniqueness rules are enforced.
6. G9 and G10 are not approved. This document is the review required before those approvals.

### Approval sequence

Recommendation, not an authorization:

1. Approve B3 alone.
2. Approve `file_assets` and `file_deletion_jobs` ahead of the rest of B11.
3. Approve B4, then B5, then B6, then B7, deferring only nullable forward foreign keys whose parents are not yet created.
4. Approve procurement tables that do not require `owner_decision_items`.
5. Approve `owner_decision_items` and `decision_options` in one slice, because the required foreign key and the optional back-reference form a cycle.
6. Approve the rest of B9, then B10, then the rest of B11, then B12 after the extra unique index is removed.
7. Approve B14 after the missing tenant unique is added. It does not wait for B13.
8. Approve B13 only as its own extension, provider, and deployment decision.

## 2. Batch assessment

Owners and modules come from the manifest. Paths are `Persistence/Configurations/{Class}Configuration.cs` and the matching domain entity. Source rows are the v3.2 `Txx` headings. Every mapped foreign key uses `ON DELETE NO ACTION` except `quotation_line_items.quotation_id`, which stays `CASCADE` because the dictionary says cascade delete. Explicit indexes below are the indexes written in the model. EF will also create a non-unique index for a foreign-key column that is not already the leading column of an index. That is the same convention already visible on B2 `IX_organisation_portfolio_items_org_id`.

Cumulative snapshot counts below assume the original batch is appended intact. They are inventory counts, not permission to generate in that order.

### B3 — `AddStaffAndSavedContractors`

Tables: T04 `owner_saved_contractors`, T05 `staff_invitations`, T06 `staff_assignments`. Owner: Dev1. Module: identity/organisation. Parents: `users`, `organisations`, and `projects` for assignments. Foreign keys: 9, all `NO ACTION`. Snapshot after an intact append: 13.

| Table | Columns | Unique | Other model notes |
|---|---:|---|---|
| `owner_saved_contractors` | 4 | `(owner_user_id, org_id)` | Both parents required. Matches section 7.2. |
| `staff_invitations` | 14 | `invite_token_hash` | `accepted_user_id` nullable. |
| `staff_assignments` | 10 | none | `permission_profile jsonb`. `org_id`, `user_id`, `project_id`, `assigned_by_user_id` required. |

No extension. No forward dependency. No open column decision. Readiness: `READY_FOR_MIGRATION_APPROVAL`. Risk: low for a create-only migration on an empty disposable database. Production deletion of an organisation remains blocked by `NO ACTION` while staff rows exist. That is the approved retention behavior, not a generation defect.

### B4 — `AddProjectAccessAndHistory`

Tables: T08 `project_attachments`, T09 `project_status_history`, T10 `private_owner_invites`, T56 `project_memberships`, T57 `project_instructions`. Owner: Dev1. Foreign keys: 15. Snapshot if appended intact: 18.

Forward relationships:

- `project_attachments.file_asset_id` nullable → `file_assets` (B11).
- `project_instructions.task_id` nullable → `project_tasks` (B6).

`project_memberships` has unique `(project_id, user_id, role)` and nullable `org_id`. `private_owner_invites` has unique `invite_token_hash`. Membership and invite rows are project-lifecycle history. Delete action stays `NO ACTION`.

Readiness at review time: `BLOCKED_BY_DEPENDENCY` for standalone generation in numeric order. The table definitions themselves are source-backed. Generate B4 only after `file_assets` exists, and either defer `task_id` until B6 or include `project_tasks` in the same scoped model with its own parents.

Execution result: those conditions were met later on 20 November 2026. `file_assets` was already migrated, and the nullable `task_id` foreign key was deferred. Migration `20261120050449_AddProjectAccessAndHistory` was generated and tested. `DEFERRED-FK-B4-PROJECT-INSTRUCTIONS-TASK` remains open.

### B5 — `AddTenderQuotationsAndAgreements`

Tables: T11 `tender_invitations`, T12 `tender_addendum_notes`, T13 `quotations`, T14 `quotation_line_items`, T15 `quotation_clarifications`, T16 `agreements`, T58 `tender_rounds`, T59 `tender_invitation_documents`, T60 `agreement_signatures`. Owner: Dev1. Foreign keys: 29. Snapshot if appended intact: 27.

Same-batch cycle: `quotations.tender_invitation_id` is required and `tender_invitations.submitted_quotation_id` is nullable. Insert the quotation first, then set the invitation pointer. `quotations.supersedes_quotation_id` is an optional self-reference. Section 7.2 uniques present in the model: `(tender_round_id, org_id)` and `(tender_invitation_id, version_no)`. `quotation_line_items.quotation_id` is the documented `CASCADE`. Check: `amount_minor_units IS NULL OR amount_minor_units >= 0`. `quotations` and `agreements` have `row_version` concurrency tokens, defaulted in the model, not database-generated on update.

`tender_invitation_documents` depends on B4 `project_attachments`. Its note `UNIQUE(invite,file)` is not mapped. See decision D1.

Child tables `quotation_line_items`, `quotation_clarifications`, `tender_invitation_documents`, and `agreement_signatures` have no `org_id` or `project_id`. The dictionary defines tenancy through the parent quotation, invitation, or agreement. That is not a missing column. Isolation for those rows is parent-based. PostgreSQL row-level security in section 7.1 is illustrative and is not in the EF model. Recommendation: treat RLS as a later deployment control, not as a column to invent.

Readiness at review time: `BLOCKED_BY_DEPENDENCY` until B4, and specifically `project_attachments`, is already migrated. The unresolved invite/file unique does not block table creation. Risk: medium, because agreements and signatures are legal evidence and the line-item cascade deletes commercial lines when a quotation row is deleted. The cascade is source-backed and must not be changed to `NO ACTION`.

Execution result: B4 was already present. Migration `20261120055005_AddTenderQuotationsAndAgreements` created the nine tables, enforced the quotation/invitation cycle with `NO ACTION`, and preserved the quotation-line `CASCADE`. `UNIQUE(invite,file)` remains `OPEN`.

### B6 — `AddExecutionTasksAndInspections`

Tables: T17 `work_packages`, T18 `milestones`, T19 `milestone_snapshots`, T20 `project_tasks`, T21 `task_chat_messages`, T22 `technical_rfis`, T23 `quality_inspections`, T61 `task_dependencies`, T62 `task_evidence`, T63 `task_state_events`, T64 `task_defect_events`. Owner: Dev2. Foreign keys: 38. Snapshot if appended intact: 38.

`task_evidence.file_asset_id` is `NOT NULL`. `task_defect_events.evidence_file_id` is nullable. `project_tasks.rectification_subtask_id` and `task_defect_events.rectification_task_id` are optional task references. `task_dependencies` has unique `(task_id, depends_on_task_id)` and check `task_id <> depends_on_task_id`. Section 7 says cycles also need a transactional recursive check. That check is application logic, not a missing column.

JSONB: `milestone_snapshots.snapshot_data`, `project_tasks.evidence_photos`, `quality_inspections.checklist_results`. Milestones and tasks carry `row_version`.

Readiness: `BLOCKED_BY_DEPENDENCY` on `file_assets` and on B0 `projects`. Dev2 API confirmation is coordination, not a column blocker. Recommendation: Dev1 can generate the source-backed tables after the file-asset dependency is ordered. Dev2 should confirm task, inspection, and evidence behavior against these tables before feature code, not before this review.

### B7 — `AddWorkforceAndDailyEvidence`

Tables: T24 `workforce_members`, T25 `attendance_records`, T26 `attendance_muster_verifications`, T27 `daily_site_reports`, T65 `workforce_daily_allocations`, T66 `daily_report_review_events`, T84 `safety_incidents`. Owner: Dev2. Foreign keys: 21. Snapshot if appended intact: 45.

Section 7.2 uniques are mapped: attendance `(project_id, workforce_member_id, date, shift_type)` and daily reports `(project_id, report_date, site_supervisor_user_id, version_no)`. The dictionary alias `UNIQUE(project,date,supervisor,version_no)` is the same physical index. It is not a second missing index. `attendance_records` uses PostgreSQL `time` for check-in and check-out, mapped as `TimeOnly`. `muster_file_asset_id` is nullable and points at B11. Allocations can reference B6 tasks.

Readiness: `BLOCKED_BY_DEPENDENCY` on B6 and, if the muster foreign key stays in the slice, on `file_assets`. The alias is resolved. Risk: medium. Muster photos and attendance are personal operational records. `NO ACTION` keeps them when a project or user delete is attempted. Retention and purge policy is still `OPEN_POLICY` and is not a column change.

### B8 — `AddProcurementAndReceipts`

Tables: T28 `material_requests`, T29 `decision_options`, T30 `external_vendors`, T31 `external_purchase_orders`, T32 `material_receipts`, T67 `purchase_order_lines`, T68 `material_receipt_lines`, T69 `vendor_quote_records`, T70 `vendor_invoice_records`. Owner: Dev2. Foreign keys: 31. Snapshot if appended intact: 54.

`decision_options.decision_item_id` is required and points at B9. `owner_decision_items.selected_option_id` points back and is nullable. Those two tables must be created in one migration, or the decision item must be created first without the back-reference. `material_requests.linked_decision_id` is nullable. Vendor quote and invoice file references are nullable and point at `file_assets`.

Checks present: purchase-order quantities and amounts, receipt quantities, vendor quote total, and vendor invoice amount. Unique `po_number`, `grn_number`, and `(org_id, vendor_id, invoice_number)` are mapped. `UNIQUE(PO,item_code)` is not. `item_code` is a real column. `PO` is not a column name. See decision D2.

Readiness: `BLOCKED_BY_DEPENDENCY` for the batch as one numeric slice. Vendors, purchase orders, receipts, lines, quotes, and invoices can be generated before decision items if `linked_decision_id` is deferred. `decision_options` cannot. The PO unique gap does not block creating the lines.

### B9 — `AddCommercialDocumentsAndHandover`

Tables: T35 `contractor_cost_plan_lines`, T36 `contractor_expenses`, T37 `machinery_rentals`, T38 `project_documents`, T39 `owner_decision_items`, T40 `variation_requests`, T41 `digital_handovers`, T42 `contractor_reviews`, T71 `document_revisions`, T72 `document_comments`, T77 `variation_line_items`, T78 `handover_events`, T79 `project_chat_threads`, T80 `project_chat_messages`, T85 `unforeseen_work_events`. Owner: Dev2. Foreign keys: 45. Snapshot if appended intact: 69.

`machinery_rentals.supplier_id` requires B8 `external_vendors`. `document_revisions.file_asset_id` is `NOT NULL`. Handover, chat, and warranty file references are nullable. Section 7.2 uniques are mapped for documents and revisions. Contractor review ratings are optional and checked as null or 1 through 5. See decision D3. Variation and handover foreign keys are high-risk retention relationships under `NO ACTION`. They do not conflict with the delete policy.

Dictionary section 7 says agreement confirmation, signed sums, and adjustment entries are financial rules. It also says a project does not become active from an invitation, quotation, or one-sided agreement. No activation trigger is mapped, and none should be invented. See decision D4.

Readiness: `BLOCKED_BY_DEPENDENCY` on B8 vendors, `file_assets`, and the decision-option cycle. Rating nullability and tax/rounding policy do not block create-table generation.

### B10 — `AddClaimsPaymentsAndAdjustments`

Tables: T33 `milestone_claims`, T34 `external_payment_records`, T73 `claim_line_items`, T74 `external_payment_events`, T75 `payment_allocations`, T76 `contract_adjustment_entries`. Owner: Dev2. Foreign keys: 20. Snapshot if appended intact: 75.

Parents include B6 milestones, B5 agreements, and nullable `file_assets`. `contract_adjustment_entries` has unique `(project_id, source_type, source_id)` and optional self-reference `reverses_entry_id`. Payment event and allocation checks require amounts greater than zero. Section 7 says totals are derived from immutable entries and that tax, retention, and rounding need a formal policy before implementation. The storage columns are mapped. No tax column or rounding function was added. See decision D5.

Readiness: `BLOCKED_BY_DEPENDENCY` on B5, B6, and `file_assets`. Policy gaps block production financial acceptance, not the physical column types. Risk: high for production use, medium for an empty create-only migration, because `NO ACTION` preserves claims, payments, and adjustments.

### B11 — `AddAdministrationFilesAndAudit`

Tables: T43 `verification_requests`, T45 `company_ai_vaults`, T46 `company_ai_knowledge_docs`, T48 `notifications`, T49 `platform_announcements`, T50 `policy_help_docs`, T52 `audit_log_events`, T81 `verification_decision_history`, T82 `notification_templates`, T83 `notification_delivery_attempts`, T87 `file_assets`, T88 `file_deletion_jobs`. Owner: Dev2. Foreign keys: 23. Snapshot if appended intact: 87.

`file_assets` and `file_deletion_jobs` are the early dependency. Their own parents are B0 only. `file_assets` checks `size_bytes >= 0` and has unique `object_key`. `org_id` and `project_id` on `file_assets` are nullable, matching the dictionary's shared asset use. Vaults have unique `org_id`. Knowledge documents reference vaults, organisations, users, and a nullable file asset. They do not reference chunks.

`audit_log_events` is append-only by the dictionary's audit note. The model has indexes on `occurred_at` descending and `(entity_type, entity_id)`. It does not create a monthly partition. Section 7 says the v3.2 baseline is unpartitioned. Notifications have the descending inbox index from section 7.2. `notification_templates` has no foreign key. Platform announcements, policy docs, templates, delivery attempts, and deletion jobs have no `org_id` or `project_id` because the dictionary scopes them as platform records or as children of a notification or file.

Readiness: split. The two file tables are `READY_FOR_MIGRATION_APPROVAL` after B0–B2. The rest is `BLOCKED_BY_DEPENDENCY` only in the sense that it should follow the file tables and should not be generated as one 12-table slice before earlier batches. B13 is not required for B11. Risk: high for audit, verification, and restriction history already covered by `NO ACTION`.

### B12 — `AddAiJobOutputs`

Tables: T86 `ai_job_runs`, T89 `ai_generated_outputs`, T90 `ai_detection_events`, T91 `ai_prediction_snapshots`, T92 `ai_voice_transcripts`, T93 `ai_feedback_records`, T94 `ai_feature_configs`. Owner: Dev2. Foreign keys: 34. Snapshot if appended intact: 94.

Parents include organisations, projects, users, `file_assets`, B7 daily reports, B9 chat and variations, and B6 tasks. None of those parents is the chunk table. Descending indexes from section 7.2 are mapped for outputs, detections, predictions, transcripts, and feedback. Checks cover confidence, horizon, probability, token budget, and retention days. `ai_feature_configs.enabled` is a column. Section 7 says it gates optional features. The flag does not by itself approve those features.

Model defect: `AiFeatureConfigConfiguration` creates three uniques: `(org_id, feature_code)`, unfiltered `feature_code`, and partial `feature_code WHERE org_id IS NULL`. The unfiltered unique is not in section 7.2 and would prevent one feature code from existing for more than one organisation. Recommendation: delete that unfiltered index before generation. Keep the composite unique and the partial platform-default unique.

Readiness: `NEEDS_SOURCE_CORRECTION` for that extra index, and `BLOCKED_BY_DEPENDENCY` on the earlier slices. The dictionary is the clearer source. The correction belongs in the EF configuration. This review does not make it.

### B13 — `AddAiDocumentChunks`

Table: T47 `company_ai_doc_chunks`. Owner: Dev2. Not mapped. Dictionary columns:

| Column | Type | Rule |
|---|---|---|
| `id` | `varchar(64)` | primary key |
| `doc_id` | `varchar(64)` | required FK to `company_ai_knowledge_docs`, cascade delete |
| `vault_id` | `varchar(64)` | required FK to `company_ai_vaults`, action not stated, so `NO ACTION` when mapped |
| `org_id` | `varchar(64)` | required FK to `organisations`, `NO ACTION` when mapped |
| `chunk_index` | `integer` | required |
| `chunk_text` | `text` | required |
| `token_count` | `integer` | required |
| `embedding` | `vector(1536)` | required |
| `metadata` | `jsonb` | default `'{}'` |
| `created_at` | `timestamptz` | required |
| `embedding_model` | `varchar(100)` | required |

Section 7.2 also calls for an index on `(org_id, doc_id)` and an HNSW index on `embedding` after the dimension is confirmed. Section 7 says retrieval must filter by `org_id` before similarity. O-08 says the current dimension is a compatibility check, not a universal constant.

Four different gates:

| Gate | Status | Reason |
|---|---|---|
| EF mapping | Blocked | The property is not configured. The local model cannot represent `vector(1536)` without a provider mapping. |
| Migration generation | Blocked | There is no mapped entity to include in a scoped model. |
| PostgreSQL execution | Blocked | pgvector was not available on the previously inspected PostgreSQL 18.7 instance. This review did not recheck the server and did not run `CREATE EXTENSION`. |
| Deployment approval | Blocked | Dimension, model version, reindex, and tenant-filter behavior still need an owner decision. |

No other batch depends on this table. Readiness: `BLOCKED_BY_PGVECTOR`.

### B14 — `AddOptionalModelLineage`

Tables: T96 `ai_dataset_snapshots`, T97 `ai_training_runs`, T98 `ai_model_versions`. Owner: Dev2. Foreign keys: 10. Parents: organisations, users, and `file_assets`. `ai_model_versions.artifact_file_id` is required. No foreign key targets T47. Snapshot after the 97-table model, with B13 still absent: 97. A later B13 mapping would make the dictionary total 98.

Dictionary registry rule for T98: `UNIQUE(org_id, model_key, model_version)` for non-null tenants, plus partial `(model_key, model_version) WHERE org_id IS NULL`. The configuration has only the partial index. Recommendation: add the named composite unique before generation. Also, "at most one active Deployed model" is an approved-rollout policy, not a mapped partial index. Do not invent that index.

Readiness: `NEEDS_SOURCE_CORRECTION` for the missing composite unique, and `BLOCKED_BY_DEPENDENCY` on `file_assets`. It is not blocked by B13. Training completion is not production deployment, per the dictionary workflow note.

## 3. Foreign-key exception analysis

Configured relationships: 289. Approved default with no extra flag: 132. Prior review flag `EXPLICIT_REVIEW`: 157. Unmapped because T47 is unmapped: `doc_id` (documented cascade), `vault_id`, and `org_id`. Total accounted: 292.

This review reclassified the 157 flags. The classification is a deletion-impact judgment. It does not change the effective action.

| Judgment | Count | Meaning |
|---|---:|---|
| Low | 132 | The unflagged approved-default relationships. No special deletion impact was identified beyond ordinary `NO ACTION`. |
| Medium | 94 | Flagged operational or project relationships. Parent delete fails until children are retained or archived. No source conflict. |
| High | 63 | Legal evidence, finance, approval, membership, handover, variation, verification, or audit. Five of these are already in B1 or B2. |
| Critical | 0 | No source-backed action conflicts with an approved legal, tenant, or integrity rule. |

High relationships already migrated, unchanged: `organisation_memberships.org_id`, `organisation_memberships.user_id`, `account_restriction_records.user_id`, `account_restriction_records.admin_user_id`, and `organisation_portfolio_items.org_id` (`CASCADE`).

High relationships still to be migrated, all `NO ACTION` unless noted:

| Relationship | Risk | Blocks generation? |
|---|---|---|
| `project_memberships.project_id`, `.user_id`, `.org_id` | Membership history survives a failed parent delete. | No |
| `quotation_line_items.quotation_id` `CASCADE` | Source requires line deletion with the quotation. Preserve it. | No |
| `agreements.project_id`, `.quotation_id`, `.org_id`, `.owner_user_id` | Signed agreement evidence. | No |
| `agreement_signatures.agreement_id`, `.signer_user_id` | Signature evidence. | No |
| `vendor_invoice_records.org_id`, `.project_id`, `.purchase_order_id`, `.vendor_id`, `.file_asset_id` | Procurement finance evidence. | No |
| `milestone_claims.project_id`, `.milestone_id`, `.approved_by_owner_user_id` | Claim approval evidence. | No |
| `external_payment_records.claim_id`, `.project_id`, `.verified_by_pm_user_id`, `.slip_file_asset_id` | External payment evidence. Not an in-app transfer. | No |
| `claim_line_items.claim_id` | Claim composition. | No |
| `external_payment_events.project_id`, `.claim_id`, `.payment_record_id`, `.actor_user_id` | Payment event history. | No |
| `payment_allocations.payment_event_id`, `.claim_id`, `.allocated_by_user_id` | Allocation history. | No |
| `contract_adjustment_entries.project_id`, `.agreement_id`, `.posted_by_user_id`, `.approved_by_owner_user_id`, `.reverses_entry_id` | Contract sum adjustments and reversals. | No |
| `variation_requests.project_id`, `.initiator_user_id`; `variation_line_items.variation_id`; `unforeseen_work_events.linked_variation_id`; `ai_detection_events.linked_variation_id` | Variation evidence. Detection linkage is nullable. | No |
| `digital_handovers.project_id`, `.handed_over_by_pm_user_id`, `.acknowledged_by_owner_user_id`, `.completion_file_asset_id`, `.warranty_file_asset_id`; `handover_events.handover_id`, `.project_id`, `.actor_user_id`, `.evidence_file_id` | Handover evidence. Owner acknowledgement is not a legal certification, per the dictionary traceability note. | No |
| `verification_requests.org_id`, `.submitted_by_user_id`, `.assigned_admin_user_id`; `verification_decision_history.verification_request_id`, `.org_id`, `.actor_admin_user_id` | Admin verification history. | No |
| `audit_log_events.actor_user_id`, `.actor_org_id`, `.project_id` | Append-only audit. Nullable actors are source-backed. | No |

The medium group is the remaining 94 flagged relationships. They are mostly `project_id`, assignment, task, tender, and workforce links. Recommendation: write a deletion and retention workflow before production parent deletes. Do not block empty create-table migrations for that workflow.

Historical review sentence: explicit cascades were exactly three in the dictionary: portfolio organisation (mapped, B2), quotation lines (mapped, and at that date not yet migrated), and chunk `doc_id` (not mapped). Do not add cascades. Quotation lines were migrated in B5. The chunk cascade remains unmapped with B13.

## 4. Dependency order

Cycles found in the mapped graph:

| Cycle | Physical insert order |
|---|---|
| `users.organisation_id` optional and `organisations.owner_pm_user_id` required | Already migrated in B0. Create the user, the organisation, then set the user's organisation. |
| `quotations.tender_invitation_id` required and `tender_invitations.submitted_quotation_id` optional | Same B5 migration. Insert the invitation with a null submitted quotation, insert the quotation, then set the pointer. |
| `decision_options.decision_item_id` required and `owner_decision_items.selected_option_id` optional | One migration. Insert the decision item with a null selection, insert the option, then set the selection. |

Optional self-references: `quotations.supersedes_quotation_id`, `project_tasks.rectification_subtask_id`, `contract_adjustment_entries.reverses_entry_id`. Insert the target row first. `task_defect_events.rectification_task_id` is an optional reference to `project_tasks`, not a second table.

Recommended generation order:

| Step | Slice | Depends on | Snapshot after |
|---:|---|---|---:|
| 1 | B3, three tables | B0–B2 | 13 |
| 2 | `file_assets`, `file_deletion_jobs` | B0 | 15 |
| 3 | B4, five tables, defer `project_instructions.task_id` | Step 2 | 20 |
| 4 | B5, nine tables | Step 3 | 29 |
| 5 | B6, eleven tables, and add the deferred instruction FK | Steps 2 and 4 | 40 |
| 6 | B7, seven tables | Step 5 | 47 |
| 7 | B8 without `decision_options`; defer `material_requests.linked_decision_id` | Steps 2 and 5 | 55 |
| 8 | `owner_decision_items` and `decision_options` together, then the deferred material-request FK | Step 7 | 57 |
| 9 | Remaining B9, fourteen tables | Steps 2, 5, and 8 | 71 |
| 10 | B10, six tables | Steps 4, 5, and 2 | 77 |
| 11 | Remaining B11, ten tables | Step 2 | 87 |
| 12 | B12, seven tables, after removing the extra unique | Steps 5, 6, 9, and 11 | 94 |
| 13 | B14, three tables, after adding the tenant unique | Step 2 | 97 |
| 14 | B13, one table | Step 11 plus pgvector | 98 only after T47 is mapped |

Historical plan note: when this table was written, steps 1–13 described 87 mapped tables that were not yet migrated, and the text said they were not generated migrations. Steps 1–4 were then executed on 20 November 2026. Steps 5–13 were executed on 21 November 2026 on `buildzync_m0_fresh_test` only. Step 14, B13, remains ungenerated because pgvector is not installed. `file_assets`, `file_deletion_jobs`, `owner_decision_items`, and `decision_options` are counted in steps 2 and 8, so they are not counted again inside B9 or B11.

B3–B12 and B14 do not require B13. Only B13 is `BLOCKED_BY_B13` in the sense that it is the blocked table. Nothing else is blocked by it.

## 5. Operation manifest

For every slice, `Up` may create only the tables in that slice, their primary keys, their source-backed checks and indexes, their foreign keys to tables already in the scoped model, and EF foreign-key indexes. `Down` may drop only those new tables, or drop only a foreign key that the same migration added to an older table. No slice may alter B0, B1, or B2 columns, keys, or indexes. No slice may install pgvector.

Status labels: source and model agree unless a row says otherwise.

| Slice | Tables | Existing-table change | Extension | Manifest status |
|---|---|---|---|---|
| B3 | 3 staff/saved tables | None | None | `READY_FOR_APPROVAL` |
| File assets | `file_assets`, `file_deletion_jobs` | None | None | `READY_FOR_APPROVAL` |
| B4 | 5 access/history tables | None if `task_id` is deferred; otherwise `AddForeignKey` cannot precede `project_tasks` | None | `BLOCKED` until the dependency choice is in the approved slice |
| B5 | 9 tender/agreement tables | None | None | `READY_FOR_APPROVAL` after B4. D1 unique remains `REQUIRES_DECISION` and stays out. |
| B6 | 11 execution tables | Add nullable `project_instructions.task_id` if it was deferred | None | `READY_FOR_APPROVAL` after file assets |
| B7 | 7 workforce tables | None | None | `READY_FOR_APPROVAL` after B6 |
| B8 procurement | 8 tables, not `decision_options` | None if `linked_decision_id` is deferred | None | `READY_FOR_APPROVAL` after B6 and file assets. D2 unique stays out. |
| Decision cycle | `owner_decision_items`, `decision_options` | Add `material_requests.linked_decision_id` after both tables exist | None | `READY_FOR_APPROVAL` as one slice |
| B9 remainder | 14 commercial/handover tables | None | None | `READY_FOR_APPROVAL` after vendors, decisions, and file assets. D3 is non-blocking. |
| B10 | 6 claim/payment tables | None | None | `READY_FOR_APPROVAL` for storage. D5 blocks production calculation acceptance only. |
| B11 remainder | 10 admin/vault/audit tables | None | None | `READY_FOR_APPROVAL` after file assets |
| B12 | 7 AI job tables | None | None | `BLOCKED` until the extra `feature_code` unique is removed |
| B14 | 3 lineage tables | None | None | `BLOCKED` until `UNIQUE(org_id, model_key, model_version)` is added |
| B13 | `company_ai_doc_chunks` | None | `vector` | `BLOCKED` |

Rollback of a slice is safe only while a later slice has not been applied and the new tables are empty. A deferred `AddForeignKey` rolls back by dropping that foreign key, not by dropping the earlier table. Do not use migration `0`. Do not roll back B0 or B1 while removing a later slice.

Historical generation rule, retained for any future slice such as B13: use a temporary copy outside the repository, include exactly the configurations in the approved closure, and copy back only the inspected migration, designer, and snapshot. Do not copy temporary relationship deletions. Do not run `migrations add` on a model that still contains unrelated unmigrated tables. That warning applied when 87 mapped tables were absent. It does not mean those tables are absent now.

## 6. Decision and approval register

| ID | Affected tables | Batch | Evidence | Blocks generation? | Blocks deployment? | Owner | Status |
|---|---|---|---|---|---|---|---|
| D1 | `tender_invitation_documents` | B5 | Note says `UNIQUE(invite,file)`. Neither token is a column. Candidates `tender_invitation_id` and `project_attachment_id` are a recommendation only. | No, if the unique is omitted | Yes, for claiming uniqueness | Dev1 / project owner | `OPEN` |
| D2 | `purchase_order_lines` | B8 | `item_code` exists. `PO` is an alias. The note is on `created_at`, not on a column pair. | No, if omitted | Yes, for claiming uniqueness | Dev1 / project owner | `OPEN` |
| D3 | `contractor_reviews` four ratings | B9 | Dictionary gives `CHECK (rating BETWEEN 1 AND 5)` and does not say `NOT NULL`. Model checks allow null. | No | No for storage. Business completeness is open. | Project owner | `OPEN_POLICY` |
| D4 | Agreements, signatures, projects | B5, B9 | Both-party evidence is described. Activation is not implied by one signature or by quotation acceptance. | No | Yes for any activation feature | Project owner | `OPEN_POLICY` |
| D5 | Money, claims, adjustments | B5, B8, B9, B10 | `BIGINT` minor units and stated `NUMERIC` scales are mapped. Section 7 requires a formal tax, retention, overflow, and rounding policy before calculation implementation. | No | Yes for financial acceptance | Project owner | `OPEN_POLICY` |
| D6 | Audit, attendance, files, AI | B7, B11, B12 | Retention prose does not add a column. `ai_feature_configs.retention_days` is only a nullable non-negative column. | No | Yes before purge jobs | Project owner | `OPEN_POLICY` |
| D7 | Child tables without their own tenant column | B5–B11 | Dictionary puts tenancy on the parent. RLS examples are not a complete policy. | No | Yes before production RLS | Project owner | `OPEN_POLICY` |
| D8 | `ai_feature_configs.feature_code` | B12 | Model has an unfiltered unique that section 7.2 does not. | Yes | Yes | Dev1 | Model does not match source |
| D9 | `ai_model_versions` | B14 | Source names both the tenant composite unique and the platform partial unique. Model has only the partial unique. | Yes | Yes | Dev1 | Model does not match source |
| D10 | `company_ai_doc_chunks.embedding` | B13 | `vector(1536)`, O-08, HNSW after confirmation | Yes | Yes | Project owner | `BLOCKED_PGVECTOR` |
| D11 | Slice order | B4–B14 | 15 forward foreign keys, 2 required | Yes for numeric order | Yes if generated in the wrong order | Dev1 | Recommendation in section 4 |
| G9 | All remaining slices | B3–B14 | This review is not generation approval | Yes | Yes | Dev1 / project owner | `PENDING` |
| G10 | Disposable execution | B3–B14 | `buildzync_m0_fresh_test` was not authorized for this task | Yes | Yes | Dev1 / project owner | `PENDING` |

## 7. Dev2 review checklist

Dev2 owns Active-to-Handover and Admin API behavior. Dev1 owns the single `BuildZyncDbContext` and the migration chain. Dev2 does not need to approve a source-backed column type before Dev1 generates it. Dev2 does need to confirm that feature work will use these tables and will not add a second context.

| Area | Tables | Confirmation requested | Dev1 can generate the source-backed tables? |
|---|---|---|---|
| Execution | B6 | Task publish, inspection, evidence, and dependency behavior | Yes, after `file_assets` is ordered |
| Workforce | B7 | Supervisor assignment, attendance, muster purge, and report publish | Yes, after B6 |
| Procurement | B8 | Vendor, GRN, and price-redacted field behavior. External vendors do not log in. | Yes, except the decision cycle |
| Commercial and handover | B9 | Variations, documents, chat, and owner acknowledgement versus legal certification | Yes, after dependencies |
| Claims and payments | B10 | Sent is not settled. No in-app transfer. | Yes, for storage |
| Admin and files | B11 | Verification, audit append-only use, and file deletion jobs | Yes |
| AI jobs | B12 | Advisory output only. Enabled flags do not approve the three conditional features. | After D8 |
| Chunks | B13 | Org filter before similarity | No |
| Optional training | B14 | Training is not automatic deployment | After D9 and `file_assets` |

## 8. Validation evidence

Commands run:

- `git branch --show-current` returned `dev1`.
- `git status --short` had 161 lines before this document was added. The worktree was already dirty. This review adds only this file.
- SHA-256 hashes of the seven migration and snapshot files, listed in section 1.
- Manifest and configuration inspection. 97 configuration files. Snapshot `ToTable` count 10.
- `dotnet test BuildZync.sln` exit 0. Domain 5 passed, Application 6 passed, Integration 10 passed, 0 failed, 0 skipped. The log showed no warning or error lines. Restore reported all projects up to date.

Not run, because this task forbids them:

- `dotnet ef migrations add`
- `dotnet ef database update`
- Any SQL against `buildzync_dev`, `buildzync_migration_test`, or `buildzync_m0_fresh_test`
- pgvector installation or `CREATE EXTENSION`
- A new PostgreSQL catalog inspection

The earlier B0–B2 disposable-database result is prior evidence. It is not a new test of B3–B14.

## 9. Gates

`PASS` means the review found source and model support. `PENDING` means a later approval is still required. G9 and G10 are pending for every slice.

| Slice | G1 | G2 | G3 | G4 | G5 | G6 | G7 | G8 | G9 | G10 |
|---|---|---|---|---|---|---|---|---|---|---|
| B3 | PASS | PASS | PASS | PASS | PASS | PASS | NOT_APPLICABLE | PASS | PENDING | PENDING |
| File assets | PASS | PASS | PASS | PASS | PASS | PASS | PASS | PASS | PENDING | PENDING |
| B4 | PASS | PASS | PASS | PASS | FAIL until file assets and the task FK are ordered | PASS | NOT_APPLICABLE | PASS | PENDING | PENDING |
| B5 | PASS | PASS | PASS | PENDING for D1 only | FAIL until B4 | PASS | NOT_APPLICABLE | PASS | PENDING | PENDING |
| B6 | PASS | PASS | PASS | PASS | FAIL until file assets | PASS | PASS | PASS | PENDING | PENDING |
| B7 | PASS | PASS | PASS | PASS | FAIL until B6 | PASS | PASS | PASS | PENDING | PENDING |
| B8 procurement | PASS | PASS | PASS | PENDING for D2 only | FAIL until B6 and file assets | PASS | PASS | PASS | PENDING | PENDING |
| Decision cycle | PASS | PASS | PASS | PASS | FAIL until ordered as one slice | PASS | PASS | PASS | PENDING | PENDING |
| B9 remainder | PASS | PASS | PASS | PASS | FAIL until vendors, decisions, and files | PASS | PASS | PASS | PENDING | PENDING |
| B10 | PASS | PASS | PASS | PASS | FAIL until B5, B6, and files | PASS | PASS | PASS | PENDING | PENDING |
| B11 remainder | PASS | PASS | PASS | PASS | PASS after file assets | PASS | PASS | PASS | PENDING | PENDING |
| B12 | PASS | PASS | PASS | FAIL on the extra unique | FAIL until earlier slices | FAIL on D8 | PASS | PASS | PENDING | PENDING |
| B14 | PASS | PASS | PASS | FAIL on the missing composite unique | FAIL until file assets | FAIL on D9 | PASS | PASS | PENDING | PENDING |
| B13 | FAIL | FAIL | FAIL | FAIL | FAIL | FAIL | PASS | PASS | PENDING | PENDING |

## 10. Batch decision matrix

| Batch | Tables | Foreign keys | Dependencies | Risk on an empty create-only migration | Blockers | Classification |
|---|---:|---:|---|---|---|---|
| B3 | 3 | 9 | B0 only | Low | G9, G10 | `READY_FOR_MIGRATION_APPROVAL` |
| B4 | 5 | 15 | B0, `file_assets`, optional B6 task | Low | Forward FKs | `BLOCKED_BY_DEPENDENCY` |
| B5 | 9 | 29 | B4 and an internal cycle | Medium | Order, D1 non-blocking | `BLOCKED_BY_DEPENDENCY` |
| B6 | 11 | 38 | `file_assets` required | Medium | Order | `BLOCKED_BY_DEPENDENCY` |
| B7 | 7 | 21 | B6 | Medium | Order | `BLOCKED_BY_DEPENDENCY` |
| B8 | 9 | 31 | B6, B9 decision cycle, files | Medium | Order, D2 non-blocking | `BLOCKED_BY_DEPENDENCY` |
| B9 | 15 | 45 | B8, files, decision cycle | Medium | Order | `BLOCKED_BY_DEPENDENCY` |
| B10 | 6 | 20 | B5, B6, files | Medium | Order. D5 blocks production finance only. | `BLOCKED_BY_DEPENDENCY` |
| B11 | 12 | 23 | File tables can lead. The other 10 follow. | Medium | Split required | `BLOCKED_BY_DEPENDENCY` |
| B12 | 7 | 34 | B6, B7, B9, B11 | Medium | Extra unique index | `NEEDS_SOURCE_CORRECTION` |
| B13 | 1 | 3 unmapped | B11 vault and knowledge docs | High | `vector(1536)` | `BLOCKED_BY_PGVECTOR` |
| B14 | 3 | 10 | `file_assets` only, not B13 | Low once the unique is added | Missing composite unique | `NEEDS_SOURCE_CORRECTION` |

`file_assets` and `file_deletion_jobs`, taken out of B11, are the second slice that can be approved. They are part of B11 in the current proposal, so the B11 row stays dependency-blocked until that split is accepted.

No batch is classified `NEEDS_DEV2_REVIEW` or `NEEDS_POLICY_DECISION` as its primary generation state. Dev2 confirmation and the open finance, retention, activation, and rating policies are real, and they block feature acceptance or production deletion behavior. They do not block an empty, source-backed create-table migration. D8 and D9 are model mismatches with text the dictionary already states, so those two batches are correction items rather than new policy questions.
