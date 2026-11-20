# Migration proposal manifest

The runtime model has 97 application tables and is intentionally ahead of the 29-table snapshot. B0, B1, B2, B3, the two early file tables, B4, and B5 are generated. Running `dotnet ef migrations add` against the full 97-table model would put the remaining 68 mapped tables into one migration. Do not do that. The rest of B11 and B6–B10, B12, and B14 still need separate authorization. B13 remains blocked by pgvector.

| Batch | Tables | Migration state | Proposed name |
|---|---|---|---|
| B0 | 3 | Generated and previously applied on the disposable database | `InitialIdentityOrganisationProject` |
| B1 | 5 | Generated and previously applied on the disposable database | `AddIdentityAuthenticationFoundation` |
| B2 | 2 | Generated and tested on `buildzync_m0_fresh_test`: `20261120024608_AddPortfolioItemsAndServiceCategories` | `AddPortfolioItemsAndServiceCategories` |
| B3 | 3 | Generated and tested on `buildzync_m0_fresh_test`: `20261120041754_AddStaffAndSavedContractors` | `AddStaffAndSavedContractors` |
| B4 | 5 | Generated and tested on `buildzync_m0_fresh_test`: `20261120050449_AddProjectAccessAndHistory`. The nullable `project_instructions.task_id` column is present. Its foreign key is deferred. | `AddProjectAccessAndHistory` |
| B5 | 9 | Generated and tested on `buildzync_m0_fresh_test`: `20261120055005_AddTenderQuotationsAndAgreements`. `UNIQUE(invite,file)` remains omitted. `project_tasks` was not included, so the deferred instruction foreign key stays open. | `AddTenderQuotationsAndAgreements` |
| B6 | 11 | Proposal only. `task_evidence.file_asset_id` can now target the migrated `file_assets` table. The migration that introduces `project_tasks` must also restore `project_instructions.task_id → project_tasks.id`. See `DEFERRED-FK-B4-PROJECT-INSTRUCTIONS-TASK`. | `AddExecutionTasksAndInspections` |
| B7 | 7 | Proposal only | `AddWorkforceAndDailyEvidence` |
| B8 | 9 | Proposal only | `AddProcurementAndReceipts` |
| B9 | 15 | Proposal only | `AddCommercialDocumentsAndHandover` |
| B10 | 6 | Proposal only | `AddClaimsPaymentsAndAdjustments` |
| B11 | 12 | Two tables migrated early: `20261120042551_AddFileAssetsAndFileDeletionJobs`. The other 10 remain proposal only. | `AddAdministrationFilesAndAudit` |
| B12 | 7 | Proposal only. Remove the extra unfiltered `feature_code` unique before generation. | `AddAiJobOutputs` |
| B13 | 1 | Blocked by pgvector | `AddAiDocumentChunks` |
| B14 | 3 | Proposal only. Add the missing tenant unique before generation. | `AddOptionalModelLineage` |

The proposed slices add tables, keys, indexes, and checks. They do not alter the B0 or B1 tables. Do not apply them to `buildzync_dev` or `buildzync_migration_test`.

Circular inserts stay valid with `NO ACTION`. Create the optional side first, then set the back-reference. The pairs are `users.organisation_id` (optional) with `organisations.owner_pm_user_id` (required), `quotations.tender_invitation_id` (required) with `tender_invitations.submitted_quotation_id` (optional), and `decision_options.decision_item_id` (required) with `owner_decision_items.selected_option_id` (optional). Self-references `quotations.supersedes_quotation_id`, `project_tasks.rectification_subtask_id`, and `contract_adjustment_entries.reverses_entry_id` are optional.
