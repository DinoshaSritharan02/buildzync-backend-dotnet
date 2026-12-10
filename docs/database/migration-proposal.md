# Migration proposal manifest

## Current status — 21 November 2026

The runtime model, the canonical snapshot, and `buildzync_m0_fresh_test` each have 97 application tables. Sixteen ordered migrations are present. B6–B14, except blocked B13, have been generated and cycle-tested on that disposable database only. They were not applied to `buildzync_dev`, `buildzync_migration_test`, or production.

B13 `company_ai_doc_chunks` remains blocked by pgvector. `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` remain unresolved. The Dev1–Dev2 develop merge is pending. M0-17 is not frozen. The B6–B14 files are uncommitted, and hosted GitHub CI has not run for them. Overall M0 is not accepted.

The detailed inventory is in `migration-baseline.md`: 289 foreign keys, 28 check constraints, and 411 public indexes including the EF history primary-key index. The previously recorded model comparison found no pending EF model changes.

Do not run `dotnet ef migrations add` against the full model to recreate these slices. B6–B10 were recovered and were not regenerated.

| Batch | Tables | Migration state | Name |
|---|---|---|---|
| B0 | 3 | Generated and tested on `buildzync_m0_fresh_test` | `20261119093531_InitialIdentityOrganisationProject` |
| B1 | 5 | Generated and tested on `buildzync_m0_fresh_test` | `20261119144426_AddIdentityAuthenticationFoundation` |
| B2 | 2 | Generated and tested on `buildzync_m0_fresh_test` | `20261120024608_AddPortfolioItemsAndServiceCategories` |
| B3 | 3 | Generated and tested on `buildzync_m0_fresh_test` | `20261120041754_AddStaffAndSavedContractors` |
| B4 | 5 | Generated and tested on `buildzync_m0_fresh_test`. B6 later restored the instruction foreign key. | `20261120050449_AddProjectAccessAndHistory` |
| B5 | 9 | Generated and tested on `buildzync_m0_fresh_test`. `UNIQUE(invite,file)` remains omitted. | `20261120055005_AddTenderQuotationsAndAgreements` |
| B6 | 11 | Generated and cycle-tested. Restores nullable `project_instructions.task_id → project_tasks.id`, `ON DELETE NO ACTION`. | `20261120171622_AddExecutionTasksAndInspections` |
| B7 | 7 | Generated and cycle-tested | `20261120172159_AddWorkforceAndDailyEvidence` |
| B8 | 8 | Generated and cycle-tested. `decision_options` is in the decision-cycle migration. `linked_decision_id` stayed nullable until that later migration. | `20261120172624_AddProcurementFoundation` |
| Decision cycle | 2 | Generated and cycle-tested. Adds both cycle foreign keys and the material-request foreign key. | `20261120172956_AddOwnerDecisionCycle` |
| B9 remainder | 14 | Generated and cycle-tested | `20261120173230_AddCommercialDocumentsAndHandover` |
| B10 | 6 | Generated and cycle-tested | `20261120182925_AddClaimsPaymentsAndAdjustments` |
| File assets | 2 | Generated earlier and tested. Not recreated by the B11 remainder. | `20261120042551_AddFileAssetsAndFileDeletionJobs` |
| B11 remainder | 10 | Generated and cycle-tested | `20261121022459_AddAdministrationNotificationsAndAudit` |
| B12 | 7 | Generated and cycle-tested. Unique `(org_id, feature_code)` and partial unique `feature_code WHERE org_id IS NULL`. | `20261121023148_AddAiJobOutputs` |
| B13 | 1 | Not generated. Blocked by pgvector. | `company_ai_doc_chunks` |
| B14 | 3 | Generated and cycle-tested. Unique `(org_id, model_key, model_version)` and partial unique `(model_key, model_version) WHERE org_id IS NULL`. No one-active-Deployed index. | `20261121023814_AddOptionalModelLineage` |

## Completed execution record

The order below is the record of the slices completed on 21 November 2026. It is not a request to generate them again.

| Order | Slice | New tables | Snapshot after | Existing-table change |
|---|---|---:|---:|---|
| 1 | B6 | 11 | 40 | Add nullable `project_instructions.task_id → project_tasks.id`, `ON DELETE NO ACTION` |
| 2 | B7 | 7 | 47 | None |
| 3 | B8 without `decision_options` | 8 | 55 | Keep nullable `material_requests.linked_decision_id` and defer its foreign key |
| 4 | Decision cycle | 2 | 57 | Create both tables, then add both cycle foreign keys and the deferred material-request foreign key |
| 5 | B9 remainder | 14 | 71 | None |
| 6 | B10 | 6 | 77 | None |
| 7 | B11 remainder | 10 | 87 | None |
| 8 | B12 | 7 | 94 | None. The corrected feature-config indexes are part of the new table |
| 9 | B14 | 3 | 97 | None. The T98 tenant unique is part of the new table |

B6 tables: `work_packages`, `milestones`, `milestone_snapshots`, `project_tasks`, `task_chat_messages`, `technical_rfis`, `quality_inspections`, `task_dependencies`, `task_evidence`, `task_state_events`, `task_defect_events`.

B7 tables: `workforce_members`, `attendance_records`, `attendance_muster_verifications`, `daily_site_reports`, `workforce_daily_allocations`, `daily_report_review_events`, `safety_incidents`.

B8 tables: `material_requests`, `external_vendors`, `external_purchase_orders`, `material_receipts`, `purchase_order_lines`, `material_receipt_lines`, `vendor_quote_records`, `vendor_invoice_records`.

Decision-cycle tables: `owner_decision_items`, `decision_options`. `decision_options.decision_item_id` is required. `owner_decision_items.selected_option_id` is nullable. The tested migration creates the item first with a null selection, creates the option, then adds the selection foreign key. `material_requests.linked_decision_id` is nullable, and its foreign key is added only after `owner_decision_items` exists.

B9 remainder: `contractor_cost_plan_lines`, `contractor_expenses`, `machinery_rentals`, `project_documents`, `variation_requests`, `digital_handovers`, `contractor_reviews`, `document_revisions`, `document_comments`, `variation_line_items`, `handover_events`, `project_chat_threads`, `project_chat_messages`, `unforeseen_work_events`.

B10 tables: `milestone_claims`, `external_payment_records`, `claim_line_items`, `external_payment_events`, `payment_allocations`, `contract_adjustment_entries`.

B11 remainder: `verification_requests`, `company_ai_vaults`, `company_ai_knowledge_docs`, `notifications`, `platform_announcements`, `policy_help_docs`, `audit_log_events`, `verification_decision_history`, `notification_templates`, `notification_delivery_attempts`.

B12 tables: `ai_job_runs`, `ai_generated_outputs`, `ai_detection_events`, `ai_prediction_snapshots`, `ai_voice_transcripts`, `ai_feedback_records`, `ai_feature_configs`.

B14 tables: `ai_dataset_snapshots`, `ai_training_runs`, `ai_model_versions`.

These nine slices are the 68 mapped tables that followed the historical 29-table B5 snapshot. `company_ai_doc_chunks` stays out. `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` stay unresolved. Tax, rounding, retention, activation, and legal-evidence rules stay open. Each slice was rolled back only while later slices were absent and the new tables were empty. A restored foreign key rolls back by `DropForeignKey`, not by dropping the earlier table.

## B6 restoration record

`project_tasks` is one of the eleven B6 tables. `project_instructions.task_id` is nullable `varchar(64)`. B6 creates `project_tasks` before `AddForeignKey` for `project_instructions.task_id → project_tasks.id` with `ON DELETE NO ACTION`. Down drops that foreign key and its index and leaves the nullable column. The relationship is present in the current 97-table snapshot and in the disposable database. The historical 29-table B5 snapshot did not contain it.
