# M0-04 sandbox database acceptance review

Status: `M0_04_T03_T06_EVIDENCE_RECORDED`. This is not M0 acceptance and not DB-AT-01 or DB-AT-02 acceptance. The agent did not connect to PostgreSQL while writing this update. The T03–T06 result below is owner-reported.

Worktree: `C:\Projects\buildzync-workspace\buildzync-dev-01`. Branch `dev-01`. HEAD `40417a5701a0209304c263b538361eeaf4a0e798`. Index empty. Dirty paths at review time were the existing 15 recovery files plus `docs/m0-final-closure.md`. This file is an additional untracked document. No protected file, migration, snapshot, or M1 file was edited.

## Evidence classes

| Class | Fact |
|---|---|
| Source, this review | 16 migration sources, 16 designers, one snapshot, 97 `b.ToTable` entries. First `20261119093531_InitialIdentityOrganisationProject`. Last `20261121023814_AddOptionalModelLineage`. No `company_ai_doc_chunks`. No `oidc_login_attempts`. No `ENABLE ROW LEVEL SECURITY` or `CREATE POLICY` under `src`. |
| Owner-supplied catalog, not reconfirmed by this agent | `buildzync_m0_pg18_vector_sandbox`, PostgreSQL 18.7: 97 application tables, 16 history rows, and catalog totals the owner reports as matching: 98 primary keys, 289 foreign keys, 28 checks, 39 non-PK unique indexes, 274 ordinary indexes, 2 `CASCADE`, 287 `NO ACTION`. |
| Owner-executed T03–T06 v2, not executed by this agent | One manual run as `buildzync_app` of `m0-04-t03-t06-SANDBOX-REVIEW-ONLY-v2.sql`, SHA-256 `28AC5972C6C831925099170466C399E50F71A041FA3C439D960D250FAF77B7F2`. Reported notices: `M0_T03_PASS`, `M0_T04_PASS`, `M0_T05_PASS`, `M0_T06_PASS`, then `M0_T03_T06_FORCED_ROLLBACK` with SQLSTATE `P0001`. Before and after, all nine tested tables had zero marker rows and zero other rows. |
| Prior offline tests, not rerun here | Domain 209, Application 81, Integration 18 with the six database-opening tests excluded, and `CHECK_PGVECTOR_STATIC_TESTS_PASSED`. |
| Still open | DB-AT-01, DB-AT-02, name-level constraint parity, migration `Down`, and the seven M0-17 tenant cases. |

Matching aggregate counts do not prove each EF constraint name, column order, or null behavior is present in the sandbox.

## Official requirements located

- M0-04, `buildzync-second-brain/08_team_coordination/milestones/BuildZync_9_Milestones_Parallel_Developer_Tasks_and_Testing_v1.0_Final.md` line 106: generate the initial migration, create/reset/upgrade a clean test database, record the manifest and rollback limits, and run migration-from-zero, replay, and FK/index smoke tests.
- Database contract `buildzync-second-brain/03_contracts/database/database_contract.md` lines 118–119:
  - DB-AT-01: a fresh PostgreSQL database migrates from empty, has the expected tables, foreign keys, and extensions, and seed applies.
  - DB-AT-02: an upgrade from the previous migration preserves existing records and supports the expected backfill; a destructive migration is flagged.
- Same contract lines 55–59: migrate from empty on a new disposable database and inspect the real catalog. Do not claim 98 physical tables until inspected. Line 69: cross-organisation isolation is enforced in backend queries and policies, optionally with reviewed RLS. RLS was not found in source.
- `docs/m0-07-acceptance.md` line 28 records DB-AT-01 and DB-AT-02 as not executed. That sentence is still true.
- `docs/test-plans/m0-17-postgres-tenant-acceptance.md` lines 17–25: seven cases, all `NOT_RUN`. HTTP status for cross-tenant denial is undecided until D9.
- `docs/m0-17-approval-matrix.md` lines 9–21: D1–D13 are `OPEN`.
- Jira BZSTD-13 was not opened in this review. Its live text is `NOT_LOCATED` here. Do not treat the milestone line as a Jira status.

DB-AT-01 also requires extensions and seed. pgvector is not installed, and no seed was applied. The empty-to-16 replay therefore cannot close DB-AT-01. DB-AT-02 is an upgrade of a database that already holds records. It is not the empty replay, and it must not be run against the populated sandbox.

## Source constraints used by later cases

Cascade, both required and both named in migration `Up` methods:

- `FK_organisation_portfolio_items_organisations_org_id` on `organisation_portfolio_items.org_id`, `ReferentialAction.Cascade`, `20261120024608_AddPortfolioItemsAndServiceCategories.cs` lines 29–34.
- `FK_quotation_line_items_quotations_quotation_id` on `quotation_line_items.quotation_id`, `ReferentialAction.Cascade`, `20261120055005_AddTenderQuotationsAndAgreements.cs` lines 517–523.

The snapshot repeats those two `DeleteBehavior.Cascade` relationships at lines 8838 and 9323. Other inspected relationships use `DeleteBehavior.NoAction`.

Unique index in configuration, physical name not overridden: `user_external_identities (issuer, subject)`, `UserExternalIdentityConfiguration.cs` lines 51–52. A second unique index is `(user_id, provider_code)` with a filter, lines 93–94. The future catalog query must read the actual index name and column order. Do not assert `UNIQUE(invite,file)` or `UNIQUE(PO,item_code)`; both are open gaps in `docs/database/schema-blockers.md`.

Check example that exists in source: `ck_quotation_line_items_amount_minor_units`, `amount_minor_units IS NULL OR amount_minor_units >= 0`. No `UseIdentityColumn` was found under Persistence. String keys are the mapped pattern. Sequence advance on rollback is still a required pre-check, not an assumed side effect.

`SyntheticDevelopmentFixtures` is an application fixture and is not a PostgreSQL seed. The later v2 SQL file is the synthetic transaction fixture. Its owner-reported run is recorded above. That run is not the DB-AT-01 seed.

## Tests that can open a database

These were not run in this phase.

| Test | Behavior |
|---|---|
| `Reviewed_model_matches_the_source_backed_inventory_without_a_new_migration` | `UseNpgsql` against the model-only port 9 string. Design-time model. Not a sandbox write. |
| `Ai_registry_indexes_follow_the_dictionary_and_the_snapshot` | Same. |
| `Identity_project_and_money_metadata_matches_the_reviewed_model_without_opening_a_database` | Same. The name is not proof; the method calls `UseNpgsql`. |
| `Development_database_health_failure_does_not_reveal_the_connection` | `GET /health/db` on a Development host. Can open Npgsql. |
| `Development_and_production_hosts_keep_one_health_route_and_dev2_skeletons` | Development path calls `/health/db`. |
| `Production_does_not_expose_database_health` | Calls `/health/db` and expects 404 because the route is not mapped. Still excluded from any uncertain run. |

No test under `tests` calls `SaveChangesAsync`, `SqlQueryRaw`, `ExecuteSqlRaw`, or `ExecuteDeleteAsync`. That absence is not a harness.

## Case matrix

| ID | Requirement | Target | Plan | Result now |
|---|---|---|---|---|
| T01 | M0-04 from-zero identity | `current_database()`, `server_version`, `pg_tables`, `__EFMigrationsHistory` | Read-only. Expect sandbox name, 18.7, 97 application tables, the 16 known IDs, no B13, no OIDC table. | BLOCKED until a new read-only approval. Owner totals are not this agent's observation. |
| T02 | M0-04 FK/index smoke | Catalog names, column order, `confdeltype` | Compare each constraint with the migration `Up` text. Aggregates are 98 PK, 289 FK, 28 checks, 39 non-PK unique indexes, 274 ordinary indexes, 2 cascade, 287 no action. Unique indexes are not table `UNIQUE` constraints; the script created indexes. | BLOCKED. Totals matching is not name-level parity. |
| T03 | v2 synthetic insert chain | Nine tables prefixed `m0t03-`, including `tender_rounds.created_at` | Owner run of v2. Notice `M0_T03_PASS`. This is not an approved seed and does not close DB-AT-01. | OWNER_VERIFIED. Agent did not execute it. |
| T04 | Not-null and amount check | `users.full_name`; `ck_quotation_line_items_amount_minor_units` | Owner run of v2. `23502` and `23514` with the null amount row kept. Notice `M0_T04_PASS`. | OWNER_VERIFIED. Agent did not execute it. |
| T05 | Two external-identity unique indexes | `IX_user_external_identities_issuer_subject` and filtered `IX_user_external_identities_user_id_provider_code` | Owner run of v2. Both returned `23505` under their own names. Notice `M0_T05_PASS`. `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` were not tested and are not claimed. `IX_users_email` remains a separate unique index. | OWNER_VERIFIED. Agent did not execute it. |
| T06 | Cascade and one no-action foreign key | Portfolio cascade, quotation-line cascade, `FK_user_external_identities_users_user_id`, `FK_organisations_users_owner_pm_user_id` | Owner run of v2. Both `23503` checks and both synthetic cascade deletes. Notice `M0_T06_PASS`. | OWNER_VERIFIED. Agent did not execute it. |
| T07 | DB-AT-04 and M0-17 cases 1–6 | Backend policy, not RLS | Application tests are separate from SQL. SQL has no RLS, so a shared login can read another organisation's rows. That is not tenant enforcement. HTTP status remains undecided until D9. Suspended-account rule is not signed. | BLOCKED. Dev2 and owner for D1, D2, D4, D9. |
| T08 | DB-AT-07 and concurrency | `projects.row_version` where mapped as a concurrency token; minor-unit columns | Assert integer minor units only where the column exists. Do not require `MoneyWire.currency`. Do not invent an activation state. | BLOCKED by D6 and D7. |
| T09 | DB-AT-02 | A new disposable database, not this sandbox | History id list and a source diff of the idempotent script are the review evidence. An upgrade-from-previous test needs its own approval and must preserve preloaded rows. | BLOCKED. The consumed replay approval does not cover this. |
| T10 | Rollback of this synthetic transaction | Nine tested tables | The owner reports `P0001` `M0_T03_T06_FORCED_ROLLBACK` and zero marker rows plus zero other rows before and after. That covers this v2 transaction only. A migration `Down` was not run. | OWNER_VERIFIED for the v2 transaction. Not a migration-downgrade proof. |
| T11 | D4 | `GET /v1/active/modules`, `GET /v1/admin/modules` | Record HTTP 200 and the absence of `RequireAuthorization`. That is not an authorization pass. | BLOCKED. Dev2 and owner. |
| T12 | Secret hygiene | Logs and assertion messages | Fail the harness if output contains `Password=`, `Host=`, or a connection string. Do not print row payloads. | Required in any future harness. Not implemented. |

## Future procedure — NOT APPROVED / DO NOT EXECUTE

1. Owner writes a new authorization that names `buildzync_m0_pg18_vector_sandbox`, the case IDs allowed, and whether writes inside one rolled-back transaction are included. Read-only catalog checks and writing tests are separate permissions.
2. Confirm `current_database()` and `current_user` with a read-only statement. Stop unless the database is exactly the sandbox. Stop if it is `buildzync_dev`, `buildzync_migration_test`, `buildzync_m0_fresh_test`, `buildzync_m1_d02_verify_20261122`, or `postgres`.
3. Use a least-privileged role approved for that run. Do not use `postgres` when a narrower role can perform the work. Do not read the API user secret into the harness.
4. Set a bounded timeout. Set `search_path` to `public` only. Open one connection. Do not run cases in parallel.
5. Record pre-counts for the touched tables.
6. `BEGIN`. Set a transaction-local marker. Use `SAVEPOINT` for each expected failure. `ROLLBACK TO SAVEPOINT` after `23502`, `23503`, `23505`, or `23514`.
7. For T06, delete only rows inserted in that transaction.
8. `ROLLBACK` on every exit, including exceptions. Then repeat the pre-count query. Stop if any count changed.
9. Inspect triggers and identity/sequence defaults before interpreting a gap in an id sequence. No identity columns were found by name search; confirm again before execution.
10. Do not run `dotnet ef database update`, `Database.Migrate`, or the 16-migration script again on this sandbox. A DB-AT-02 rebuild belongs on a different disposable database named in a later approval.

## Owner-executed T03–T06 evidence

The owner manually ran v2 once against `buildzync_m0_pg18_vector_sandbox` as `buildzync_app`. This agent did not run it and did not see the client screen. The recorded result is the owner's report:

- File hash matches the reviewed v2 file: `28AC5972C6C831925099170466C399E50F71A041FA3C439D960D250FAF77B7F2`.
- Notices, in the reported set: `M0_T03_PASS`, `M0_T04_PASS`, `M0_T05_PASS`, `M0_T06_PASS`.
- Final exception: `M0_T03_T06_FORCED_ROLLBACK`, SQLSTATE `P0001`.
- Pre/post counts: zero marker rows and zero other rows on `users`, `organisations`, `organisation_portfolio_items`, `user_external_identities`, `projects`, `tender_rounds`, `tender_invitations`, `quotations`, and `quotation_line_items`.

The v1 authorization and the later v2 authorization are both consumed. This update does not authorize another run.

## Minimum evidence still required for formal M0-04 acceptance

T03–T06 are recorded. Formal M0-04 acceptance still needs:

1. Name-level catalog parity. The owner has reported matching aggregate counts. Each foreign key, check, and index name and column order has not been compared with the migration `Up` text by this agent.
2. DB-AT-01 remains open. The contract still requires the expected extension and an approved seed. The v2 rows were synthetic, rolled back, and are not that seed. pgvector is not installed.
3. DB-AT-02 remains open. It requires an upgrade from a previous migration on a different disposable database, with existing records preserved. The empty replay and this sandbox transaction are not that test.
4. A migration `Down` or other recorded rollback limit for the 16-migration chain. The v2 `P0001` rollback covers only the synthetic transaction.

## Remaining Dev1 M0 work, in priority order

| Priority | Item | State | Next evidence |
|---|---|---|---|
| 1 | M0-04 formal close | T03–T06 owner-verified; DB-AT-01 and DB-AT-02 open | Name-level catalog comparison, then a separate DB-AT-02 database. Extension and seed stay on DB-AT-01. |
| 2 | M0-17 | BLOCKED | Signed D1–D13, then the seven tenant cases. Decisions are listed below. |
| 3 | M0-02 and B13 | BLOCKED | Owner decision on pgvector install and vector width before any B13 migration. |
| 4 | M0-06 / D4 | PARTIAL | Production disposition for anonymous `GET /v1/active/modules` and `GET /v1/admin/modules`. |
| 5 | M0-01 | PARTIAL | One live `/health/db` observation. |
| 6 | M0-05 | PARTIAL | D6 money JSON and D7 project activation. |
| 7 | M0-03 | PARTIAL | 97 mapped tables remain the baseline. B13 is the missing proposed table. |
| 8 | M0-07 | PARTIAL | Hosted CI, and any approved Dev2 schema rebuild. |

## M0-17 decisions still required

These rows are `OPEN` in `docs/m0-17-approval-matrix.md`. This list does not sign them.

| ID | Decision still required | Who decides |
|---|---|---|
| D1 | Which `ActorContext` is canonical: domain `Guid` / `ProjectOwner`, application `string` / `Owner`, or an explicit mapping. | Dev1 and Dev2 |
| D2 | One role-name translation across CSV actors, Google `OWNER` / `CONTRACTOR_PM`, and domain `ProjectOwner`. | Dev1 and Dev2 |
| D3 | Whether the six `*Behavior` `Guid` ids stay non-persistent or map to EF string ids. | Dev2 proposes; Dev1 approves any migration |
| D4 | Production policy for the two anonymous module routes that return HTTP 200. | Dev2, with owner acceptance |
| D5 | Whether the M0-17 freeze contains only the 10 typed API operations or waits for more typing. | Owner, with Dev1 and Dev2 |
| D6 | One money JSON shape among `MoneyAmount`, `MoneyAmountDto`, and `MoneyWire`. | Owner |
| D7 | Whether two-party signature activates a project. Current boundary is `OPEN_POLICY`. | Owner, then Dev1 |
| D8 | Confirm Dev2 owns the Colombo Villa ACTIVE fixture and that it is not a live project. | Dev2, acknowledged by Dev1 |
| D9 | Whether cross-tenant denial requires a later disposable-database run, and which HTTP status it uses. | Dev1 session boundary; Dev2 protected reads |
| D10 | Keep onboarding and session issuance in M1, and do not treat an onboarding ticket as a session. | Dev1 |
| D11 | Record that a green Dev1 suite does not cover Dev2 authorization tests. | Dev1 and Dev2 |
| D12 | Each of Dev3–Dev7 checks the typed operations their client consumes. No parity is claimed. | Dev3, Dev4, Dev5, Dev6, Dev7 |
| D13 | Leave B13 out of the M0-17 signature. | Owner, then Dev1 |

## Permission request

The v2 T03–T06 run is already reported and is not granted again by this file. No further database action is approved here.
