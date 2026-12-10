# M0-02 PostgreSQL and pgvector readiness

> **Historical PG18 audit, superseded on 2026-11-24.** Do not use its installation paths, old sandbox name, or outstanding-environment-blocker claims for current setup. See the final reconciliation in [`postgresql-environment.md`](postgresql-environment.md): pgAdmin identity, extension 0.8.7 activation, and vector functionality are USER_VERIFIED; PG19 service/binaries, installed extension files, and automated tests are CODEX_VERIFIED. Codex CLI SQL is NOT_RUN because no secure sandbox-specific CLI connection is configured. Local environment evidence is ready for review; changes are uncommitted and formal acceptance is pending. B13 remains independent.

Date: 2026-11-22. Worktree `dev-01`, HEAD `40417a5701a0209304c263b538361eeaf4a0e798`. This note is not M0-02 completion and not approval to install pgvector or to connect to a database.

Jira BZSTD-11 is To Do. The milestone line is M0-02 in `BuildZync_9_Milestones_Parallel_Developer_Tasks_and_Testing_v1.0_Final.md`. Database contract `03_contracts/database/database_contract.md` is version 1.0, status `DESIGN_PROPOSED`, and asks for PostgreSQL 16+ and pgvector only when an approved embedding model requires it. Database/ER v3.2 proposes 98 tables. Table T47 `company_ai_doc_chunks` includes `embedding vector(1536)` and says that width is valid only for a verified model. Open item O-08 says `vector(1536)` is a compatibility check, not a universal decision.

## Facts and assumptions

Facts below come from this checkout, the local filesystem, and the Windows service list. No database connection was opened. Binary `--version` output was not collected, so a version string is not claimed from the folder name.

| Check | Result |
|---|---|
| SDK `dotnet --version` | `10.0.401`. Installed SDKs also include `10.0.301`. `global.json` pins `10.0.401`. |
| Projects | Eight projects, each `net10.0`. |
| EF and Npgsql | `Microsoft.EntityFrameworkCore.Design` 10.0.3. `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3. No Pgvector package reference. |
| Migration files | 16 source files, 16 designers, one `BuildZyncDbContextModelSnapshot.cs`. |
| Snapshot | 97 `b.ToTable(` entries. The text `company_ai_doc_chunks` is absent. |
| Committed connection settings | `appsettings.json` and `appsettings.Development.json` have no connection-string section and no password field. Synthetic fixtures default to false. |
| Secret file | A user-secrets file exists outside the repository for the API project. The `BuildZyncDb` key is present and non-empty. `secrets.json` is listed in `.gitignore`. The value was not printed. |
| PostgreSQL install directory | `C:\Program Files\PostgreSQL\18` exists. `psql.exe`, `pg_config.exe`, `pg_ctl.exe`, and `postgres.exe` exist under its `bin` directory. They are not on `PATH`. |
| Client, server binary, and running service | The client and server binaries are files on disk. Windows service `postgresql-x64-18` is Running and Automatic. The running server version was not queried. |
| pgvector files | A search under `C:\Program Files\PostgreSQL` found no `vector.control` and no `vector.dll`. That is not a query of `pg_available_extensions`. |
| Extension enabled in a database | NOT_RUN. |
| Fresh database connectivity | NOT_RUN. |
| Docker | `docker` is not on `PATH`. No Compose file is in this repository. |
| CI | `.github/workflows/backend-ci.yml` restores, builds, and tests. It does not start PostgreSQL. |

Assumption, not a fact: the running service belongs to the PostgreSQL 18 binaries in that directory. The service name matches that install, and no connection confirmed it.

## B13

`company_ai_doc_chunks` is proposed table 47 in Database/ER v3.2. Its foreign keys point at `company_ai_knowledge_docs`, `company_ai_vaults`, and `organisations`. The dictionary also names an HNSW index after the dimension is confirmed. The manifest marks the table `BLOCKED_PGVECTOR`. It is not in the snapshot.

Unresolved before any B13 migration:

- Embedding model and vector width. `vector(1536)` stays a provisional dictionary value.
- Minimum pgvector version and the PostgreSQL major version it must match.
- Whether Dev2 or Dev1 owns the entity text, and that Dev1 remains the only author of the ordered migration.
- Index type and the rule that retrieval filters by organisation before similarity.
- A Npgsql or Pgvector package choice compatible with EF Core 10. No package is added by this note.

Prerequisites before Dev1 writes that migration: owner acceptance of the model and width, a disposable database where the extension is shown available, and a reviewed schema proposal. The current 16-migration chain stays unchanged until then.

## Acceptance gates

| Gate | State |
|---|---|
| .NET 10 solution and no committed database password | SATISFIED for this checkout |
| Reproducible PostgreSQL and pgvector environment on a clean machine | PARTIAL. Binaries and a running service exist on this machine. Docker, PATH entries, and extension files do not. |
| Fresh database connectivity | NOT_RUN |
| Extension available and extension enabled | NOT_RUN. Files were absent in the searched install tree. |
| Credential non-leakage under a live connection | NOT_RUN |
| B13 table and vector column | NOT_RUN. Correctly absent from the model. |

## Later checks, after a separate owner authorization

Do not use `buildzync_dev` or `buildzync_migration_test`. Authorize one new disposable database by name. Do not run `scripts/check-pgvector.ps1` as it stands: it opens a connection and its allowed names include those two protected databases.

On the approved disposable target only, record:

- server version from `current_setting('server_version')`
- whether `vector` is in `pg_available_extensions`
- whether `vector` is in `pg_extension`
- the connected database name and role, without printing the connection string

Installing the extension, creating the database, or generating a migration is a later owner decision, not part of this audit.

## Owner checklist before any install

- Confirm the running server version independently of the `18` directory name.
- Choose an approved pgvector build that matches that server, or decide not to install it yet.
- Keep the extension out of protected databases.
- Keep secrets in user secrets or an environment variable. Do not add them to `appsettings`.
- Decide the embedding width before a B13 migration is requested.
- Leave M0-02 To Do until connectivity and extension evidence exist for the disposable database.

## Final Dev1 task-log patch prepared on 2026-11-24

Second Brain was inspected at `4c50e56347c05ba68e5877f450c7ca5b5b1be159`, with its only checked-out worktree on `Dev3`. No documentation branch was switched or edited. Apply the exact task-row patch below on the authorized Dev1 documentation branch after checking the old row still matches. Do not apply it to another developer's branch or move M0-02 to Completed Work History before review/merge acceptance. The current task, history and change-request logs were inspected; none were modified. CR-DEV1-01's remaining embedding/schema policy must not be treated as an M0-02 environment blocker.

This is a zero-context unified diff. Its old row exactly matches the inspected task log, and `git apply --unidiff-zero --check <patch-file>` was CODEX_VERIFIED with exit 0. That command only checks applicability; no patch was applied to Second Brain. Recheck on the authorized branch before applying it.

```diff
diff --git a/Dev_log/Dev1/Dev1_Task_worked.md b/Dev_log/Dev1/Dev1_Task_worked.md
--- a/Dev_log/Dev1/Dev1_Task_worked.md
+++ b/Dev_log/Dev1/Dev1_Task_worked.md
@@ -9 +9 @@
-| M0-02 — PostgreSQL & pgvector Development Environment | In Progress / Blocked | Branch `Dev3` | pgvector extension unavailable in local Windows dev environment; blocks table B13 `company_ai_doc_chunks` | Static scripts pass; live extension query blocked pending pgvector decision |
+| M0-02 — PostgreSQL & pgvector Development Environment | Implemented and environment verified; review/merge/formal acceptance pending | Backend `DEV01-M0-M1`, baseline `7c78086e0260a0dcdad8c493911858c445100646`; local uncommitted changes; no PR | Dev1 accountable; Dev3 actual implementation contributor temporarily acting as Dev1, assisted by Codex. User performed native install and sandbox SQL checks. B13/model/dimension remain independent downstream decisions. | CODEX_VERIFIED 2026-11-24: PG19 readiness and vector files/default 0.8.7; P2 fixes verified, diagnostic 143/143 including 2 saved-baseline comparisons; restore/build exit 0; .NET 427 passed, 0 failed, 4 skipped. USER_VERIFIED pgAdmin: PostgreSQL 19.0, exact `buildzync_m002_pgvector_sandbox`, vector 0.8.7 available/enabled, L2 distance 5.196152422706632. Codex CLI SQL NOT_RUN; no sandbox-specific CLI credentials configured. Evidence: backend `docs/database/postgresql-environment.md`. |
```
