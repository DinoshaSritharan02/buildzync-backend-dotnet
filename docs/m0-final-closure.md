# M0 final closure evidence

Date: 2026-11-23. Worktree `dev-01`, HEAD `40417a5701a0209304c263b538361eeaf4a0e798`. This note does not accept M0, sign D1–D13, install pgvector, or approve `vector(1536)`.

## Source versus database

Source, verified in this run: 16 migration sources, 16 designers, one snapshot, 97 `b.ToTable` entries. First `20261119093531_InitialIdentityOrganisationProject`. Last `20261121023814_AddOptionalModelLineage`. `company_ai_doc_chunks` and the OIDC migration are absent. The only content diff is `scripts/check-pgvector.ps1`. Seven other porcelain paths match HEAD bytes and show as modified because `core.autocrlf` is on.

Owner sandbox evidence, not rechecked here: one manual replay of `m0-16-idempotent-from-empty.sql` on `buildzync_m0_pg18_vector_sandbox` only. pgAdmin showed 97 application tables and 16 history rows. Catalog SQL was not run by this agent.

Read-only catalog script, hash `279454A1669CFEC26FC0DB9BE2B05F1105D8A58121AE13755F89EB01580904F2`: `C:\Projects\BuildZync-Recovery\m0-migration-review\m0-sandbox-readonly-acceptance.sql`. It contains `SELECT` only and names that sandbox. Do not run it from Cursor. Expected, if the replay is still intact: database name `buildzync_m0_pg18_vector_sandbox`; server version 18.7; 97 application tables; 16 history rows; last id `20261121023814_AddOptionalModelLineage`; 98 primary keys including history; 289 foreign keys; 28 checks; 39 unique indexes excluding primary keys; 274 ordinary indexes; 2 cascade foreign keys; 287 `NO ACTION` foreign keys. `company_ai_doc_chunks` must be absent. `vector_available` and `vector_enabled` are expected false. `UNIQUE(invite,file)` and `UNIQUE(PO,item_code)` are absent on purpose and are not proven constraints.

## Commands and results

`dotnet restore BuildZync.sln` and `dotnet build BuildZync.sln --no-restore`: 0 warnings, 0 errors. SDK pin remains 10.0.401. All eight projects target `net10.0`.

- Domain: 209 passed, 0 failed.
- Application: 81 passed, 0 failed.
- Integration: 18 passed, 0 failed. Filter excluded `Reviewed_model_matches_the_source_backed_inventory_without_a_new_migration`, `Ai_registry_indexes_follow_the_dictionary_and_the_snapshot`, `Identity_project_and_money_metadata_matches_the_reviewed_model_without_opening_a_database`, `Development_database_health_failure_does_not_reveal_the_connection`, `Development_and_production_hosts_keep_one_health_route_and_dev2_skeletons`, and `Production_does_not_expose_database_health`.
- `powershell.exe -NoProfile -File scripts\check-pgvector.Tests.ps1`: `CHECK_PGVECTOR_STATIC_TESTS_PASSED`. No live `psql`.

## Task status

| Task | Status | Missing proof |
|---|---|---|
| M0-01 | PARTIAL | Source and offline tests pass. Live `/health/db` was not called. |
| M0-02 | BLOCKED | pgvector is not installed. Extension state was not re-queried. |
| M0-03 | PARTIAL | 97 mapped tables. B13 is the missing proposed table. Live constraint counts are `NOT_RUN`. |
| M0-04 | PARTIAL | Owner-verified T03–T06 v2: four PASS notices, `P0001` `M0_T03_T06_FORCED_ROLLBACK`, and zero/zero counts on the nine tables. Aggregate catalog counts are owner-reported. DB-AT-01, DB-AT-02, and name-level constraint parity remain open. The agent did not run the SQL. |
| M0-05 | PARTIAL | Identity tests passed. Money currency and project activation stay `OPEN_POLICY`. |
| M0-06 | PARTIAL | Fail-closed interfaces passed. Anonymous Dev2 module routes are not an approved production boundary. |
| M0-07 | PARTIAL | One Dev1 migration chain. No approved Dev2 proposal was rebuilt. Hosted CI was not run. |
| M0-17 | BLOCKED | D1–D13 unsigned in `docs/m0-17-approval-matrix.md`. Seven tenant cases in `docs/test-plans/m0-17-postgres-tenant-acceptance.md` are `NOT_RUN`. |

The owner-reported T03–T06 run covers the synthetic transaction, two unique indexes, the amount check, one not-null violation, two cascade foreign keys, one no-action foreign key, and that transaction's rollback. It does not complete DB-AT-01 or DB-AT-02, and it does not prove tenant isolation.

## Dev1 alone versus sign-off

Dev1 can keep the 16/97 source baseline, the offline suites, and the read-only catalog script. Dev1 cannot close M0-02, B13, or M0-17 alone.

Dev2 and the owner still need a fail-closed production decision for anonymous `GET /v1/active/modules` and `GET /v1/admin/modules`, which return HTTP 200 (D4). Then: one `ActorContext` and one role-name table (D1, D2); Dev2 `Guid` behavior ids versus canonical string EF ids (D3); ACTIVE fixture ownership and the live tenant-test split (D8, D9, D11); which API v2.4 rows are frozen (D5); one money JSON shape (D6); whether two-party signature activates a project (D7). Do not treat this file as those signatures.

## Next actions

1. Compare foreign-key, check, and index names with the migration `Up` text. Aggregate counts are already owner-reported.
2. Keep DB-AT-01 open until the extension and an approved seed exist. Keep DB-AT-02 on a different disposable database.
3. Dev2 and the owner sign D1–D13, starting with D4 for the two anonymous module routes. Do not treat this file as those signatures.
4. Owner decides whether pgvector is installed later, and the embedding width, before any B13 migration.
