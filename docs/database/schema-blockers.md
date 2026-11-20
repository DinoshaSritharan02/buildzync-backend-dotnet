# Schema blocker register

Updated 20 November 2026 after the approved `NO ACTION` default. A missing delete action is no longer a blocker.

| Item | Status | Why it remains open |
|---|---|---|
| `company_ai_doc_chunks` | BLOCKED_PGVECTOR | `embedding vector(1536)` needs pgvector. It is not installed and was not created. |
| `contractor_reviews` ratings | Mapped optional | The dictionary gives a 1–5 check and does not say `NOT NULL`. Nullability was not invented as required. |
| `tender_invitation_documents` uniqueness | OPEN | B5 `20261120055005_AddTenderQuotationsAndAgreements` omitted `UNIQUE(invite,file)`. Neither alias is a physical column, and section 7.2 does not list the constraint. Duplicate invitation/file rows are not prevented. Do not guess a replacement index. |
| `purchase_order_lines` uniqueness | Index not created | The note says `UNIQUE(PO,item_code)` and does not name `purchase_order_id`. |
| `daily_site_reports` alias | Resolved by section 7.2 | The physical unique index is mapped. |
| Tax, rounding, retention, legal evidence, activation | OPEN_POLICY | Storage columns are mapped. No tax, purge, or activation rule was added. |
| Dev2 feature behavior | Not this task | Dev2 still owns Active-to-Handover and Admin API behavior. This run mapped persistence only. |
| `DEFERRED-FK-B4-PROJECT-INSTRUCTIONS-TASK` | OPEN | `project_tasks` is T20 in B6, not one of the nine B5 tables. B5 did not create it and did not add the foreign key. `project_instructions.task_id` remains nullable `varchar(64)` without a database constraint. |
