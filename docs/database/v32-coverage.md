# v3.2 table coverage

## Current status — 21 November 2026

Source: Database/ER v3.2 data dictionary. 98 proposed tables, 1180 columns, 292 foreign keys. The EF model maps 97 tables. The canonical snapshot and `buildzync_m0_fresh_test` also have those 97 application tables, applied by 16 migrations. Physical evidence is in `migration-baseline.md`.

`company_ai_doc_chunks` is the unmapped table and is blocked by pgvector. The two unresolved uniqueness aliases are `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)`. `daily_site_reports` uniqueness was resolved from section 7.2 and is not one of those open aliases. The Dev1–Dev2 develop merge is pending. M0-17 is not frozen. The B6–B14 migration files are uncommitted, and hosted GitHub CI has not run for them. This schema was not applied to `buildzync_dev`, `buildzync_migration_test`, or production. Overall M0 is not accepted.

The table statuses below are the mapping classification used while the model was built. `ALREADY_MAPPED` and `NEWLY_MAPPED` do not mean the table is absent from the current snapshot. Every mapped row is in the 97-table snapshot. Only `BLOCKED_PGVECTOR` is outside it.

Global foreign-key default, approved by the project owner on 20 November 2026: an undocumented delete action is PostgreSQL `ON DELETE NO ACTION`. Explicit dictionary actions override that default.

| Measure | Count |
|---|---:|
| Proposed tables | 98 |
| Mapped | 97 |
| Blocked by pgvector | 1 |
| Configured foreign keys | 289 |

## Tables

| ID | Table | Batch | Status | Feature owner |
|---|---|---|---|---|
| 01 | `users` | B0 | ALREADY_MAPPED | Dev1 |
| 02 | `organisations` | B0 | ALREADY_MAPPED | Dev1 |
| 03 | `organisation_portfolio_items` | B2 | ALREADY_MAPPED | Dev1 |
| 04 | `owner_saved_contractors` | B3 | NEWLY_MAPPED | Dev1 |
| 05 | `staff_invitations` | B3 | NEWLY_MAPPED | Dev1 |
| 06 | `staff_assignments` | B3 | NEWLY_MAPPED | Dev1 |
| 07 | `projects` | B0 | ALREADY_MAPPED | Dev1 |
| 08 | `project_attachments` | B4 | NEWLY_MAPPED | Dev1 |
| 09 | `project_status_history` | B4 | NEWLY_MAPPED | Dev1 |
| 10 | `private_owner_invites` | B4 | NEWLY_MAPPED | Dev1 |
| 11 | `tender_invitations` | B5 | NEWLY_MAPPED | Dev1 |
| 12 | `tender_addendum_notes` | B5 | NEWLY_MAPPED | Dev1 |
| 13 | `quotations` | B5 | NEWLY_MAPPED | Dev1 |
| 14 | `quotation_line_items` | B5 | NEWLY_MAPPED | Dev1 |
| 15 | `quotation_clarifications` | B5 | NEWLY_MAPPED | Dev1 |
| 16 | `agreements` | B5 | NEWLY_MAPPED | Dev1 |
| 17 | `work_packages` | B6 | NEWLY_MAPPED | Dev2 |
| 18 | `milestones` | B6 | NEWLY_MAPPED | Dev2 |
| 19 | `milestone_snapshots` | B6 | NEWLY_MAPPED | Dev2 |
| 20 | `project_tasks` | B6 | NEWLY_MAPPED | Dev2 |
| 21 | `task_chat_messages` | B6 | NEWLY_MAPPED | Dev2 |
| 22 | `technical_rfis` | B6 | NEWLY_MAPPED | Dev2 |
| 23 | `quality_inspections` | B6 | NEWLY_MAPPED | Dev2 |
| 24 | `workforce_members` | B7 | NEWLY_MAPPED | Dev2 |
| 25 | `attendance_records` | B7 | NEWLY_MAPPED | Dev2 |
| 26 | `attendance_muster_verifications` | B7 | NEWLY_MAPPED | Dev2 |
| 27 | `daily_site_reports` | B7 | NEWLY_MAPPED | Dev2 |
| 28 | `material_requests` | B8 | NEWLY_MAPPED | Dev2 |
| 29 | `decision_options` | B8 | NEWLY_MAPPED | Dev2 |
| 30 | `external_vendors` | B8 | NEWLY_MAPPED | Dev2 |
| 31 | `external_purchase_orders` | B8 | NEWLY_MAPPED | Dev2 |
| 32 | `material_receipts` | B8 | NEWLY_MAPPED | Dev2 |
| 33 | `milestone_claims` | B10 | NEWLY_MAPPED | Dev2 |
| 34 | `external_payment_records` | B10 | NEWLY_MAPPED | Dev2 |
| 35 | `contractor_cost_plan_lines` | B9 | NEWLY_MAPPED | Dev2 |
| 36 | `contractor_expenses` | B9 | NEWLY_MAPPED | Dev2 |
| 37 | `machinery_rentals` | B9 | NEWLY_MAPPED | Dev2 |
| 38 | `project_documents` | B9 | NEWLY_MAPPED | Dev2 |
| 39 | `owner_decision_items` | B9 | NEWLY_MAPPED | Dev2 |
| 40 | `variation_requests` | B9 | NEWLY_MAPPED | Dev2 |
| 41 | `digital_handovers` | B9 | NEWLY_MAPPED | Dev2 |
| 42 | `contractor_reviews` | B9 | NEWLY_MAPPED | Dev2 |
| 43 | `verification_requests` | B11 | NEWLY_MAPPED | Dev2 |
| 44 | `account_restriction_records` | B1 | ALREADY_MAPPED | Dev2 |
| 45 | `company_ai_vaults` | B11 | NEWLY_MAPPED | Dev2 |
| 46 | `company_ai_knowledge_docs` | B11 | NEWLY_MAPPED | Dev2 |
| 47 | `company_ai_doc_chunks` | B13 | BLOCKED_PGVECTOR | Dev2 |
| 48 | `notifications` | B11 | NEWLY_MAPPED | Dev2 |
| 49 | `platform_announcements` | B11 | NEWLY_MAPPED | Dev2 |
| 50 | `policy_help_docs` | B11 | NEWLY_MAPPED | Dev2 |
| 51 | `service_categories` | B2 | ALREADY_MAPPED | Dev1 |
| 52 | `audit_log_events` | B11 | NEWLY_MAPPED | Dev2 |
| 53 | `organisation_memberships` | B1 | ALREADY_MAPPED | Dev1 |
| 54 | `auth_sessions` | B1 | ALREADY_MAPPED | Dev1 |
| 55 | `auth_challenges` | B1 | ALREADY_MAPPED | Dev1 |
| 56 | `project_memberships` | B4 | NEWLY_MAPPED | Dev1 |
| 57 | `project_instructions` | B4 | NEWLY_MAPPED | Dev1 |
| 58 | `tender_rounds` | B5 | NEWLY_MAPPED | Dev1 |
| 59 | `tender_invitation_documents` | B5 | NEWLY_MAPPED | Dev1 |
| 60 | `agreement_signatures` | B5 | NEWLY_MAPPED | Dev1 |
| 61 | `task_dependencies` | B6 | NEWLY_MAPPED | Dev2 |
| 62 | `task_evidence` | B6 | NEWLY_MAPPED | Dev2 |
| 63 | `task_state_events` | B6 | NEWLY_MAPPED | Dev2 |
| 64 | `task_defect_events` | B6 | NEWLY_MAPPED | Dev2 |
| 65 | `workforce_daily_allocations` | B7 | NEWLY_MAPPED | Dev2 |
| 66 | `daily_report_review_events` | B7 | NEWLY_MAPPED | Dev2 |
| 67 | `purchase_order_lines` | B8 | NEWLY_MAPPED | Dev2 |
| 68 | `material_receipt_lines` | B8 | NEWLY_MAPPED | Dev2 |
| 69 | `vendor_quote_records` | B8 | NEWLY_MAPPED | Dev2 |
| 70 | `vendor_invoice_records` | B8 | NEWLY_MAPPED | Dev2 |
| 71 | `document_revisions` | B9 | NEWLY_MAPPED | Dev2 |
| 72 | `document_comments` | B9 | NEWLY_MAPPED | Dev2 |
| 73 | `claim_line_items` | B10 | NEWLY_MAPPED | Dev2 |
| 74 | `external_payment_events` | B10 | NEWLY_MAPPED | Dev2 |
| 75 | `payment_allocations` | B10 | NEWLY_MAPPED | Dev2 |
| 76 | `contract_adjustment_entries` | B10 | NEWLY_MAPPED | Dev2 |
| 77 | `variation_line_items` | B9 | NEWLY_MAPPED | Dev2 |
| 78 | `handover_events` | B9 | NEWLY_MAPPED | Dev2 |
| 79 | `project_chat_threads` | B9 | NEWLY_MAPPED | Dev2 |
| 80 | `project_chat_messages` | B9 | NEWLY_MAPPED | Dev2 |
| 81 | `verification_decision_history` | B11 | NEWLY_MAPPED | Dev2 |
| 82 | `notification_templates` | B11 | NEWLY_MAPPED | Dev2 |
| 83 | `notification_delivery_attempts` | B11 | NEWLY_MAPPED | Dev2 |
| 84 | `safety_incidents` | B7 | NEWLY_MAPPED | Dev2 |
| 85 | `unforeseen_work_events` | B9 | NEWLY_MAPPED | Dev2 |
| 86 | `ai_job_runs` | B12 | NEWLY_MAPPED | Dev2 |
| 87 | `file_assets` | B11 | NEWLY_MAPPED | Dev2 |
| 88 | `file_deletion_jobs` | B11 | NEWLY_MAPPED | Dev2 |
| 89 | `ai_generated_outputs` | B12 | NEWLY_MAPPED | Dev2 |
| 90 | `ai_detection_events` | B12 | NEWLY_MAPPED | Dev2 |
| 91 | `ai_prediction_snapshots` | B12 | NEWLY_MAPPED | Dev2 |
| 92 | `ai_voice_transcripts` | B12 | NEWLY_MAPPED | Dev2 |
| 93 | `ai_feedback_records` | B12 | NEWLY_MAPPED | Dev2 |
| 94 | `ai_feature_configs` | B12 | NEWLY_MAPPED | Dev2 |
| 95 | `user_external_identities` | B1 | ALREADY_MAPPED | Dev1 |
| 96 | `ai_dataset_snapshots` | B14 | NEWLY_MAPPED | Dev2 |
| 97 | `ai_training_runs` | B14 | NEWLY_MAPPED | Dev2 |
| 98 | `ai_model_versions` | B14 | NEWLY_MAPPED | Dev2 |

## Unspecified nullability

These columns do not say `NOT NULL` or `NULL`. They are mapped as optional.

- `contractor_reviews.rating_overall`
- `contractor_reviews.rating_punctuality`
- `contractor_reviews.rating_quality`
- `contractor_reviews.rating_budget`

## Unresolved uniqueness text

These two notes do not use physical column names, so no index was created from them.

- `tender_invitation_documents`: UNIQUE(invite,file)
- `purchase_order_lines`: UNIQUE(PO,item_code)

`daily_site_reports`: the note UNIQUE(project,date,supervisor,version_no) was resolved by the physical unique index in section 7.2. It is not an open alias.
