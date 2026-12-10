# Migration baseline

## Current status — 21 November 2026

This is the current database status. The sections from “M0-04 evidence” through “B5 tender, quotation and agreement evidence” are historical test records. Their table counts, snapshot hashes, and “final disposable state” sentences describe the database at the end of that earlier test. They are not the current schema.

Current verified baseline, on `buildzync_m0_fresh_test` only:

- Runtime model, canonical snapshot, and disposable PostgreSQL each have 97 application tables.
- Public tables: 98, including `__EFMigrationsHistory`.
- Applied migrations: 16. The ordered IDs are listed in the B6–B14 section below.
- Foreign keys: 289. `NO ACTION`: 287. `CASCADE`: 2, the portfolio key and the quotation-line key.
- Check constraints: 28.
- Public indexes: 411, including the EF history primary-key index. The migration chain matches 410 indexes after that history index is excluded.
- Non-history constraints matching the chain: 414, which is 97 primary keys, 289 foreign keys, and 28 checks.
- `company_ai_doc_chunks` is not mapped and was not created. pgvector is not installed.
- `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` remain unresolved aliases.
- The Dev1–Dev2 develop merge is pending. M0-17 is not frozen.
- The nine B6–B14 migration pairs are uncommitted. Hosted GitHub CI has not run for them.
- Nothing in this chain was applied to `buildzync_dev`, `buildzync_migration_test`, or production.
- Overall M0 is not accepted.

## M0-04 evidence

Historical B0/B1 test record from 20 November 2026. The “still uncommitted” sentence and the two-migration order describe that test, not the current 16-migration working tree.

Task ID: M0-04.

Test date: 20 November 2026.

Branch: `dev1`. The B0 and B1 migration files are still uncommitted. No commit was created by this run.

Database tested: `buildzync_m0_fresh_test` on PostgreSQL 18, host `127.0.0.1`, port `5432`, user and owner `buildzync_app`.

`buildzync_dev` and `buildzync_migration_test` were not modified. The user-secret database name remained `buildzync_dev`. The disposable target was supplied only through a process-local environment variable.

Migration order:

1. `20261119093531_InitialIdentityOrganisationProject`
2. `20261119144426_AddIdentityAuthenticationFoundation`

The history row for B1 records EF product version `10.0.4`.

## Source inventory

The migration source declares:

- 8 application tables
- 13 foreign keys, all `NO ACTION`
- 4 check constraints
- 7 non-primary unique indexes
- 8 application primary-key indexes
- 11 non-unique foreign-key indexes
- 1 `__EFMigrationsHistory` primary-key index

That inventory totals 27 indexes. PostgreSQL reported the same counts. The partial unique predicate is `("link_status")::text = 'Active'::text`. The Google check is `("provider_code")::text = 'google'::text`.

## Executed results

| Step | Result |
|---|---|
| Safety preflight | Pass. Target, owner, and user matched. All eight application tables were empty. No pending migration. |
| B0 + B1 schema | Pass. 8 application tables, 9 public tables, 2 history rows, 13 foreign keys, 4 checks, 27 indexes. |
| B1 rollback | Pass. EF reverted `20261119144426_AddIdentityAuthenticationFoundation`. 3 application tables, 4 public tables, 1 history row, 4 foreign keys, 3 checks, 11 indexes. The five B1 tables were gone. |
| B0 preservation | Pass. `users`, `organisations`, and `projects` remained, with their original keys, checks, and indexes. |
| B1 reapplication | Pass. EF applied `20261119144426_AddIdentityAuthenticationFoundation`. The full schema and partial unique predicate returned. |
| Replay | Pass. The second `dotnet ef database update` reported `No migrations were applied. The database is already up to date.` History and schema counts were unchanged. |
| Source hashes | Pass. SHA-256 values were identical before and after. |

Commands:

```powershell
dotnet ef database update 20261119093531_InitialIdentityOrganisationProject --project src/BuildZync.Infrastructure/BuildZync.Infrastructure.csproj --startup-project src/BuildZync.Api/BuildZync.Api.csproj --context BuildZync.Infrastructure.Persistence.BuildZyncDbContext
dotnet ef database update --project src/BuildZync.Infrastructure/BuildZync.Infrastructure.csproj --startup-project src/BuildZync.Api/BuildZync.Api.csproj --context BuildZync.Infrastructure.Persistence.BuildZyncDbContext
dotnet ef database update --project src/BuildZync.Infrastructure/BuildZync.Infrastructure.csproj --startup-project src/BuildZync.Api/BuildZync.Api.csproj --context BuildZync.Infrastructure.Persistence.BuildZyncDbContext
dotnet build BuildZync.sln
dotnet test BuildZync.sln --no-build
```

`dotnet build` succeeded with 0 warnings and 0 errors.

`dotnet test` result: 17 passed, 0 failed, 0 skipped. Domain 5, Application 4, Integration 8. The integration project includes the architecture, EF model, and migration-chain tests.

## Source hashes

| File | SHA-256 |
|---|---|
| `20261119093531_InitialIdentityOrganisationProject.cs` | `079F9D8D9D14043CC2170C3EB38BA9CB27667D5AE45500855E1FF47FCE90BF65` |
| `20261119093531_InitialIdentityOrganisationProject.Designer.cs` | `ACF1865B0D30CC141897C963A2EFEF2A05546C9D426D0678D3ACCD611D77130D` |
| `20261119144426_AddIdentityAuthenticationFoundation.cs` | `A8E2E0E7671A168900B8D6F764F4EB8E84B09B72396464A4F7C8DFBA8124CA04` |
| `20261119144426_AddIdentityAuthenticationFoundation.Designer.cs` | `D13A139B305CA7BFF21BE42EB0DD9F1F128032A16FED2CCA7BF208A133784C17` |
| `BuildZyncDbContextModelSnapshot.cs` | `68A58D727C6255000622B2B4422622C1191CF0095DF5119043B7E1CFC9035DF1` |

These historical values are the raw Windows working-copy hashes, including CRLF. The migration governance test now hashes CRLF as LF before comparison. Its expected values are the Git blob hashes, so Windows and Linux checkouts compare the same source bytes. A change other than a CRLF pair still changes the hash.

## State after the B1 round trip

After the earlier B1 round trip, `buildzync_m0_fresh_test` was at B1. It had both history rows, 8 empty application tables, 13 `NO ACTION` foreign keys, 4 checks, and 27 indexes. The database was not dropped.

## Rollback limits

- B1 `Down` was executed on `buildzync_m0_fresh_test` only. It drops the five B1 tables and leaves B0 intact. B1 was then reapplied.
- B0 `Down` was not executed. It would drop `users`, `organisations`, and `projects`.
- Rollback to migration `0` was not executed.
- No application rows were present, so this run does not prove preservation of existing data.

## Mapped scope

Eight of the 98 proposed v3.2 tables are mapped:

- `users`, `organisations`, `projects`
- `user_external_identities`, `auth_sessions`, `auth_challenges`
- `organisation_memberships`, `account_restriction_records`

The B0/B1 chain passed migration-from-zero testing on the disposable database in the earlier run, and that run passed rollback, reapplication, and replay. The in-memory model contains 97 of the 98 proposed tables. The canonical snapshot now contains the 15 tables from B0, B1, B2, B3, and the early file-asset slice. `company_ai_doc_chunks` remains unmapped because `embedding` is `vector(1536)`. The approved foreign-key default is `ON DELETE NO ACTION` unless the dictionary states another action. That does not finish physical M0-04 deployment, and it does not accept the overall M0 milestone.

## B2 evidence

Historical. The snapshot count in this section is the count at the end of the B2 test.

Task IDs: M0-03 and M0-04. Date: 20 November 2026. Branch: `dev1`. No commit was created.

Migration: `20261120024608_AddPortfolioItemsAndServiceCategories`.

The migration was generated from an isolated copy whose configuration discovery contained exactly the 8 existing tables plus `organisation_portfolio_items` and `service_categories`. The temporary host guard and the removed configurations were not copied back. The original runtime model still has 97 application tables. The snapshot has 10.

`Up` creates only those two tables, the portfolio primary key, the service-category primary key, the portfolio foreign key to `organisations` with `ON DELETE CASCADE`, the foreign-key index `IX_organisation_portfolio_items_org_id`, and the unique index `IX_service_categories_code`. `Down` drops only those two tables. B0 and B1 migration hashes were unchanged before and after the copy.

Disposable database: `buildzync_m0_fresh_test` only. Protected databases were not used.

| Step | Result |
|---|---|
| Preflight | At B1: 8 empty application tables, 13 `NO ACTION` foreign keys, 4 checks, 27 indexes. The two B2 tables were absent. |
| Apply | History gained `20261120024608_AddPortfolioItemsAndServiceCategories`, product version `10.0.4`. |
| Physical check | 10 empty application tables, 11 public tables, 14 foreign keys. Portfolio delete action `c`. The other 13 remain `a`. 4 checks. 31 indexes. |
| Rollback to B1 | B2 history row and both tables removed. Counts returned to 8 tables, 13 foreign keys, 4 checks, 27 indexes. |
| Reapply | Same 10-table physical result, including the cascade foreign key. |
| Replay | `No migrations were applied. The database is already up to date.` The schema inventory matched the post-reapply inventory. |

Final disposable state: B2. Three history rows. 10 empty application tables. 14 foreign keys. 4 checks. 31 indexes.

Snapshot SHA-256: `4BDE2592E03F8CA7C30AEE4BDA0322F7958E7096A5697AAECC635C7096A62D0D`.

B3–B14 were not migrated by the B2 run. The later B3 and early file-asset evidence is recorded below. pgvector still blocks `company_ai_doc_chunks`. Overall M0 is not accepted.

## B3 and early file-asset evidence

Historical. The snapshot hashes in this section are the hashes at the end of those tests.

Task IDs: M0-03 and M0-04. Date: 20 November 2026. Branch: `dev1`. No commit was created.

Two isolated scoped models were used. The first contained the 10 B0–B2 tables plus T04 `owner_saved_contractors`, T05 `staff_invitations`, and T06 `staff_assignments`. The second contained those 13 tables plus `file_assets` and `file_deletion_jobs`. Both scopes were checked before generation: 13 tables and 23 foreign keys, then 15 tables and 27 foreign keys, with one cascade and the rest `NO ACTION`. Temporary host guards and removed configurations were not copied back. The original runtime model still has 97 configuration files.

B3 migration: `20261120041754_AddStaffAndSavedContractors`.

`Up` creates only the three B3 tables, their primary keys, nine `NO ACTION` foreign keys to `users`, `organisations`, or `projects`, unique indexes on `(owner_user_id, org_id)` and `invite_token_hash`, and the EF foreign-key indexes. `staff_assignments.permission_profile` is `jsonb NOT NULL DEFAULT '{}'`. `is_active` defaults to true. `Down` drops only those three tables.

Early file migration: `20261120042551_AddFileAssetsAndFileDeletionJobs`.

This slice was generated after B3 because `file_assets` depends only on B0 and later batches need it before their own foreign keys. The other 10 B11 tables were not included. `Up` creates only `file_assets` and `file_deletion_jobs`, check `ck_file_assets_size_bytes`, unique `object_key`, the `(status, queued_at)` index, and four `NO ACTION` foreign keys. `Down` drops `file_deletion_jobs` and then `file_assets`.

Disposable database: `buildzync_m0_fresh_test` only.

| Step | B3 result | File-slice result |
|---|---|---|
| Start | B2: 10 empty application tables, 14 foreign keys, 4 checks, 31 indexes | B3: 13 empty application tables, 23 foreign keys, 4 checks, 44 indexes |
| Apply | 13 application tables, 14 public tables, 4 history rows, 23 foreign keys, 4 checks, 44 indexes | 15 application tables, 16 public tables, 5 history rows, 27 foreign keys, 5 checks, 52 indexes |
| Delete actions | Nine new foreign keys are `a`. Portfolio remains `c`. | Four new foreign keys are `a`. Portfolio remains `c`. |
| Rollback | To B2. Counts returned to 10 tables, 14 foreign keys, 4 checks, 31 indexes. | To B3. Counts returned to 4 history rows, 14 public tables, 23 foreign keys, 4 checks, 44 indexes. Both file tables were absent. |
| Reapply and replay | Reapply restored the 13-table schema. Replay reported no new migration. The inventories matched. | Reapply restored the 15-table schema. Replay reported no new migration. The inventories matched. |

All application tables checked during these steps were empty. B0, B1, and B2 source hashes were unchanged. B3 source hash stayed `0E6C2671974856A379FE5261357EEDBB6BD2FDD97F58207D50D3B5B9E4E36D9C` after the file migration was added.

Snapshot progression: `4BDE2592E03F8CA7C30AEE4BDA0322F7958E7096A5697AAECC635C7096A62D0D` (10 tables), then `03A398F45CC3D4C438C55F59D248533A692F1F2FBD6A0C5766A427AF3C9C72BB` (13 tables), then `B193DF2FA726DF2DF91E36943C1DE80558345293F3B0A99F8F5C373BD6DB91C7` (15 tables).

Final disposable state: early file slice. History rows are B0, B1, B2, `20261120041754_AddStaffAndSavedContractors`, and `20261120042551_AddFileAssetsAndFileDeletionJobs`, all product version `10.0.4`. 15 empty application tables. 27 foreign keys, of which one is `CASCADE` and 26 are `NO ACTION`. 5 checks. 52 indexes.

82 mapped tables remained unmigrated at the end of the file slice. The remaining B11 tables are `verification_requests`, `company_ai_vaults`, `company_ai_knowledge_docs`, `notifications`, `platform_announcements`, `policy_help_docs`, `audit_log_events`, `verification_decision_history`, `notification_templates`, and `notification_delivery_attempts`. The next section records the later B4 execution.

## B4 project access and history evidence

Historical. “Final disposable state: B4” means the end of this test, before B5.

Task IDs: M0-03 and M0-04. Date: 20 November 2026. Branch: `dev1`. No commit was created.

The isolated model contained the existing 15 tables plus T08 `project_attachments`, T09 `project_status_history`, T10 `private_owner_invites`, T56 `project_memberships`, and T57 `project_instructions`. The scope check reported 20 tables, 41 foreign keys, one cascade, and 40 `NO ACTION` relationships. The only omitted relationship was `project_instructions.task_id → project_tasks.id`. The column stayed `character varying(64)` and nullable. `file_asset_id` was included because `file_assets` already exists. Temporary host guards and the temporary relationship omission were not copied back. The canonical `ProjectInstructionConfiguration` still declares `HasOne<ProjectTask>()`. The original runtime model still has 97 configuration files.

B4 migration: `20261120050449_AddProjectAccessAndHistory`.

`Up` has five `CreateTable` operations and 15 `CreateIndex` operations. The new foreign keys are the 14 relationships to `projects`, `users`, `organisations`, and `file_assets`. All use the Npgsql default `ON DELETE NO ACTION`. Unique indexes are `invite_token_hash` and `(project_id, user_id, role)`. `permission_profile` is `jsonb NOT NULL DEFAULT '{}'`. `version_no` defaults to 1. No check constraint was added. `Down` drops only the five B4 tables. No `project_tasks` operation was generated.

`DEFERRED-FK-B4-PROJECT-INSTRUCTIONS-TASK`: when a separately approved migration introduces `project_tasks`, it must also add the source-backed foreign key from `project_instructions.task_id` to `project_tasks.id`. The canonical relationship remains configured, so a future scoped model that includes `project_tasks` can detect the difference from this 20-table snapshot. The foreign key is not enforced now.

Disposable database: `buildzync_m0_fresh_test` only. Owner and user: `buildzync_app`.

| Step | Result |
|---|---|
| Start | Early file slice: 15 empty application tables, 16 public tables, 5 history rows, 27 foreign keys, 1 cascade, 26 `NO ACTION`, 5 checks, 52 indexes |
| Apply | 20 application tables, 21 public tables, 6 history rows, 41 foreign keys, 1 cascade, 40 `NO ACTION`, 5 checks, 72 indexes |
| Forward key | `task_id` is nullable `character varying(64)`. `to_regclass('public.project_tasks')` is null. No B4 foreign key references `project_tasks`. |
| Rollback | To `20261120042551_AddFileAssetsAndFileDeletionJobs`. Counts returned to 5 history rows, 16 public tables, 27 foreign keys, 1 cascade, 26 `NO ACTION`, 5 checks, 52 indexes. All five B4 tables were absent. |
| Reapply | Restored the 20-table schema and the same 41/1/40/5/72 inventory. |
| Replay | `No migrations were applied. The database is already up to date.` The schema inventory matched the post-reapply inventory. |

All checked application tables were empty. B0 through the early file migration hashes were unchanged. The previous snapshot hash `B193DF2FA726DF2DF91E36943C1DE80558345293F3B0A99F8F5C373BD6DB91C7` remains the 15-table hash. The new 20-table snapshot hash is `B2F80E97B4F442B8919694C5254B9A92B24D13CDC3648DA068E60BAD17B1E77C`.

Final disposable state: B4. History rows are B0, B1, B2, `20261120041754_AddStaffAndSavedContractors`, `20261120042551_AddFileAssetsAndFileDeletionJobs`, and `20261120050449_AddProjectAccessAndHistory`, all product version `10.0.4`. 20 empty application tables. 41 foreign keys, of which one is `CASCADE` and 40 are `NO ACTION`. 5 checks. 72 indexes.

77 mapped tables remained unmigrated at the end of B4. The later B5 execution is recorded below.

## B5 tender, quotation and agreement evidence

Historical B5-era record. The 29-table snapshot and the statement that B6 had not started were true at the end of this test on 20 November 2026. The next section replaces them.

Task IDs: M0-03 and M0-04. Date: 20 November 2026. Branch: `dev1`. No commit was created.

The isolated model contained the existing 20 tables plus T11 `tender_invitations`, T12 `tender_addendum_notes`, T13 `quotations`, T14 `quotation_line_items`, T15 `quotation_clarifications`, T16 `agreements`, T58 `tender_rounds`, T59 `tender_invitation_documents`, and T60 `agreement_signatures`. The scope check reported 29 tables, 70 foreign keys, 2 cascades, and 68 `NO ACTION` relationships. `project_tasks` was absent. The temporary omission of `project_instructions.task_id → project_tasks.id` was not copied back. The canonical configuration still declares that relationship.

`project_tasks` is T20 in B6, so CASE B applies. B5 does not restore `DEFERRED-FK-B4-PROJECT-INSTRUCTIONS-TASK`. The nullable `task_id` column remains, and the foreign key stays absent.

The internal cycle is `quotations.tender_invitation_id` required and `tender_invitations.submitted_quotation_id` nullable. Both use `ON DELETE NO ACTION`. The migration creates `quotations` before `tender_invitations`, creates the nullable submitted-quotation foreign key with the invitation table, and adds `FK_quotations_tender_invitations_tender_invitation_id` after both tables exist. `quotations.supersedes_quotation_id` is an optional self-reference created with `quotations`. Down drops the submitted-quotation foreign key before dropping `quotations`, then drops the nine B5 tables. It does not drop any B0–B4 table.

`quotation_line_items.quotation_id` is the documented `ON DELETE CASCADE`. The other 28 new foreign keys are `NO ACTION`. The portfolio cascade is unchanged. Check `ck_quotation_line_items_amount_minor_units` is `amount_minor_units IS NULL OR amount_minor_units >= 0`.

`UNIQUE(invite,file)` is a note on `tender_invitation_documents.created_by_user_id`. `invite` and `file` are not column names, and section 7.2 does not list this unique. The migration creates no replacement unique index. Duplicate invitation/file rows are possible until a later approved decision. The omission stays `OPEN`.

B5 migration: `20261120055005_AddTenderQuotationsAndAgreements`.

`Up` has nine `CreateTable` operations, 32 `CreateIndex` operations, and five `AddForeignKey` operations. The five unique indexes are `tender_ref_no`, `(tender_round_id, org_id)`, `quotation_ref_no`, `(tender_invitation_id, version_no)`, and `contract_ref_no`. `Down` removes the cycle foreign key and drops only the nine B5 tables.

Disposable database: `buildzync_m0_fresh_test` only. Owner and user: `buildzync_app`.

| Step | Result |
|---|---|
| Start | B4: 20 empty application tables, 21 public tables, 6 history rows, 41 foreign keys, 1 cascade, 40 `NO ACTION`, 5 checks, 72 indexes |
| Apply | 29 application tables, 30 public tables, 7 history rows, 70 foreign keys, 2 cascades, 68 `NO ACTION`, 6 checks, 113 indexes |
| Deferred key | `task_id` remains nullable `character varying(64)`. `project_tasks` is absent. No foreign key references it. |
| Rollback | To `20261120050449_AddProjectAccessAndHistory`. Counts returned to 6 history rows, 21 public tables, 41 foreign keys, 1 cascade, 40 `NO ACTION`, 5 checks, 72 indexes. All nine B5 tables were absent. |
| Reapply | Restored the 29-table schema and the same 70/2/68/6/113 inventory. |
| Replay | `No migrations were applied. The database is already up to date.` The schema inventory matched the post-reapply inventory. |

All checked application tables were empty. B0 through B4 hashes were unchanged. The 20-table snapshot hash `B2F80E97B4F442B8919694C5254B9A92B24D13CDC3648DA068E60BAD17B1E77C` remains the B4 hash. The new 29-table snapshot hash is `846D3ABF84306483DB05582C9DF48CDE12B0EA451DCFBF321518173522BF636A`.

Final disposable state: B5. History ends at `20261120055005_AddTenderQuotationsAndAgreements`, product version `10.0.4`. 29 empty application tables. 70 foreign keys, of which two are `CASCADE` and 68 are `NO ACTION`. 6 checks. 113 indexes.

Historical conclusion at the end of the B5 test: 68 mapped tables remained unmigrated, B6 was the next slice, the B12 unfiltered unique and the missing B14 tenant unique were still model defects, and physical coverage was 29 of 98 proposed tables. Those defects were later corrected and migrated. `UNIQUE(invite,file)`, `UNIQUE(PO,item_code)`, and the pgvector block remained open. Overall M0 was not accepted then and is not accepted now.




## B6–B14 recovery and completion evidence

This section is the current physical evidence. Date: 21 November 2026. Branch: `dev1`. HEAD stayed `b3b6378fd28af2ce1c6fcb027e7816f0a7c146b7`. No commit, push, merge, or protected-database connection was made. The user-secret database name is a protected database and was not used. Every EF and psql command forced `Database=buildzync_m0_fresh_test` on `127.0.0.1` as `buildzync_app`, and checked `current_database()`, `current_user`, and owner before changing schema. `buildzync_dev`, `buildzync_migration_test`, and production were not migration targets.

Ordered migration history:

1. `20261119093531_InitialIdentityOrganisationProject`
2. `20261119144426_AddIdentityAuthenticationFoundation`
3. `20261120024608_AddPortfolioItemsAndServiceCategories`
4. `20261120041754_AddStaffAndSavedContractors`
5. `20261120042551_AddFileAssetsAndFileDeletionJobs`
6. `20261120050449_AddProjectAccessAndHistory`
7. `20261120055005_AddTenderQuotationsAndAgreements`
8. `20261120171622_AddExecutionTasksAndInspections`
9. `20261120172159_AddWorkforceAndDailyEvidence`
10. `20261120172624_AddProcurementFoundation`
11. `20261120172956_AddOwnerDecisionCycle`
12. `20261120173230_AddCommercialDocumentsAndHandover`
13. `20261120182925_AddClaimsPaymentsAndAdjustments`
14. `20261121022459_AddAdministrationNotificationsAndAudit`
15. `20261121023148_AddAiJobOutputs`
16. `20261121023814_AddOptionalModelLineage`

B6–B10 already existed and were not regenerated. Their CRLF-normalized SHA-256 hashes matched the values recorded before rollback. Reverse rollback from B10 to B5, forward reapply, and idempotent replay all matched the migration artifacts: table names, primary keys, foreign keys, check constraints, and indexes. Application tables stayed empty. B6 rollback left nullable `project_instructions.task_id` and removed its foreign key and index. Decision-cycle rollback left nullable `material_requests.linked_decision_id` and removed its foreign key and index.

| Slice | Migration | Snapshot tables | Cycle |
|---|---|---:|---|
| B6 | `20261120171622_AddExecutionTasksAndInspections` | 40 | Rollback, reapply, replay. Catalog matched. |
| B7 | `20261120172159_AddWorkforceAndDailyEvidence` | 47 | Rollback, reapply, replay. Catalog matched. |
| B8 | `20261120172624_AddProcurementFoundation` | 55 | Rollback, reapply, replay. Catalog matched. |
| Decision cycle | `20261120172956_AddOwnerDecisionCycle` | 57 | Rollback, reapply, replay. Catalog matched. |
| B9 remainder | `20261120173230_AddCommercialDocumentsAndHandover` | 71 | Rollback, reapply, replay. Catalog matched. |
| B10 | `20261120182925_AddClaimsPaymentsAndAdjustments` | 77 | Rollback, reapply, replay. Catalog matched. |
| B11 remainder | `20261121022459_AddAdministrationNotificationsAndAudit` | 87 | Isolated 87-table model. Apply, rollback to B10, reapply, replay. Ten tables only. `file_assets` was not recreated. |
| B12 | `20261121023148_AddAiJobOutputs` | 94 | Isolated 94-table model. Apply, rollback to B11, reapply, replay. Feature-config uniques are `(org_id, feature_code)` and partial `feature_code WHERE org_id IS NULL`. |
| B14 | `20261121023814_AddOptionalModelLineage` | 97 | Full 97-table model, excluding `company_ai_doc_chunks`. Apply, rollback to B12, reapply, replay. Tenant unique is `(org_id, model_key, model_version)`. Partial unique is `(model_key, model_version) WHERE org_id IS NULL`. No one-active-Deployed index. |

Final disposable inventory after B14 replay: database `buildzync_m0_fresh_test`, user and owner `buildzync_app`, 16 history rows, 97 empty application tables, 98 public tables, 414 non-history constraints matching the migration chain, 410 non-history indexes, and no rows in application tables. The two `CASCADE` foreign keys remain the B2 portfolio key and the B5 quotation-line key. The restored instruction and material-request foreign keys are `NO ACTION`.

Final snapshot hash: `66F63E19569AAB3A1972864F47154BBD5B664BFA82F0FD84DB5E6A9E486B2FA8`. Runtime model scope check: 97 tables, `company_ai_doc_chunks` absent. Temporary scoped copies stayed outside the repository. `ScopeModelDump` was not copied back.

A later read-only catalog check on the same disposable database confirmed 289 foreign keys, 28 check constraints, and 411 public indexes. That index count includes the history primary-key index, so it is one higher than the 410 migration-chain indexes above. The 414 non-history constraints are the 97 primary keys, 289 foreign keys, and 28 checks. Local `dotnet test BuildZync.sln` passed 23 tests. The previously recorded model comparison reported no pending EF model changes. This audit’s documentation update did not rerun that comparison.

`UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` stay unresolved. Tax, rounding, retention, activation, and legal-evidence rules stay open. B13 `company_ai_doc_chunks` stays blocked because pgvector is not installed. The Dev1–Dev2 develop merge is still pending. M0-17 is not frozen. The B6–B14 files remain uncommitted, so hosted GitHub CI has not run for them. M0 is not accepted.

## Open schema decisions

- Physical identifier type remains the proposed `VARCHAR(64)` baseline, not an approved permanent policy.
- An undocumented foreign-key delete action uses the approved `ON DELETE NO ACTION` default. The two documented `CASCADE` keys are `organisation_portfolio_items.org_id` and `quotation_line_items.quotation_id`.
- `organisation_memberships` uses the literal unfiltered unique `(org_id, user_id)`. Re-join history is unresolved.
- Status and role values stay strings. Approved transition tables are `OPEN_POLICY`.
- Money columns may be mapped as minor units, but live amounts must not be populated while tax, rounding, and backfill are `OPEN_POLICY`.
- pgvector and embedding width are unresolved. Do not add a vector column in this state.
- Admin metadata allowlist, agreement evidence, retention, and GPS remain unresolved.
