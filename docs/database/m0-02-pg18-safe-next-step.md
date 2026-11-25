# M0-02 PostgreSQL 18 next step

> **Superseded on 2026-11-24.** Keep the PG18 paths, fixed sandbox name, and proposed steps below as historical context only. Current evidence is in [`postgresql-environment.md`](postgresql-environment.md): PostgreSQL 19 is ready and pgvector 0.8.7 files are CODEX_VERIFIED; the user reports successful native installation, sandbox creation/authentication, activation and distance SQL as USER_VERIFIED. Codex CLI SQL is NOT_RUN. The earlier missing-environment blockers were resolved manually; review/merge/formal acceptance remains pending.

Status: PROPOSED / NOT EXECUTED. Date: 2026-11-22. This note does not connect to PostgreSQL, install pgvector, create a database, or accept M0-02.

## A. Local files and service

These commands do not open a database. They report the binaries on disk.

| Binary | Absolute path | Reported version |
|---|---|---|
| `psql.exe` | `C:\Program Files\PostgreSQL\18\bin\psql.exe` | psql (PostgreSQL) 18.7 |
| `postgres.exe` | `C:\Program Files\PostgreSQL\18\bin\postgres.exe` | postgres (PostgreSQL) 18.7 |
| `pg_config.exe` | `C:\Program Files\PostgreSQL\18\bin\pg_config.exe` | PostgreSQL 18.7 |
| `pg_ctl.exe` | `C:\Program Files\PostgreSQL\18\bin\pg_ctl.exe` | pg_ctl (PostgreSQL) 18.7 |

`pg_config --sharedir` returned `C:/PROGRA~1/POSTGR~1/18/share`. `pg_config --pkglibdir` returned `C:/PROGRA~1/POSTGR~1/18/lib`. The long paths are `C:\Program Files\PostgreSQL\18\share` and `C:\Program Files\PostgreSQL\18\lib`.

Windows service `postgresql-x64-18` is Running, start mode Auto, and its service path matches the PostgreSQL 18 install. The live server version from `current_setting('server_version')` is NOT_TESTED. A binary version is not that query.

## B. pgvector files

Absent, checked at the paths derived from this install:

- `C:\Program Files\PostgreSQL\18\share\extension\vector.control`
- `C:\Program Files\PostgreSQL\18\share\extension\vector--0.8.7.sql`
- `C:\Program Files\PostgreSQL\18\lib\vector.dll`

No file matching `vector*` was in the extension directory. Whether an extension is enabled inside a database is NOT_TESTED.

## C. Compatibility references

Fetched on 2026-11-22 and not installed:

- pgvector 0.8.7 README, tag `v0.8.7`: https://github.com/pgvector/pgvector/blob/v0.8.7/README.md . The Windows section shows a build with `PGROOT=C:\Program Files\PostgreSQL\18`.
- pgvector changelog: https://github.com/pgvector/pgvector/blob/master/CHANGELOG.md . Release 0.8.1 (2025-09-04) added support for Postgres 18 rc1. Release 0.8.7 is dated 2026-10-01.
- Docker tags in that README include `pg18` for 0.8.7. Docker is not present on this machine, and no image was pulled.

This shows upstream documents a Windows build against PostgreSQL 18. It does not prove that a binary built elsewhere matches this 18.7 install. Embedding width `vector(1536)` remains `BLOCKED_MODEL_DECISION`.

## D. `scripts/check-pgvector.ps1` was not run

Source inspection only:

- The parameter allows only `buildzync_m0_fresh_test`, `buildzync_dev`, and `buildzync_migration_test`. The last two are protected and must not be used.
- It reads a local user secret when `BUILDZYNC_CHECK_CONNECTION` is empty, then connects with `psql`.
- Its SQL reads `pg_extension`, `pg_available_extensions`, and database names. It does not run `CREATE EXTENSION`.
- It can print a server version and database names. It redacts some connection text, but running it is still a database connection.

Proposed change for a later review, not applied: require an explicit database name with no default; require a second switch that names the disposable target; reject `buildzync_dev` and `buildzync_migration_test`; do not fall back to those names; do not create an extension; do not print credentials; keep the default path read-only. Any install command stays in a separate, explicitly approved path.

## E. Proposed disposable name

`buildzync_m0_pg18_vector_sandbox` is a proposed name only. It was not authorized and was not created.

## F. Protected databases

`buildzync_dev` and `buildzync_migration_test` must not be contacted, listed as allowed targets, migrated, or used for `CREATE EXTENSION`.

## Later gates

1. The owner authorizes the disposable name and one read-only connection check against that name only.
2. The owner separately authorizes installing the extension, if the check shows it is absent.
3. The owner approves the embedding model and vector width before any B13 migration. `vector(1536)` is not approved.
4. Only after those approvals, create the new disposable database and run a clean migration replay with the target verified. Do not replay into a protected database.

## Known blockers

B13 `company_ai_doc_chunks` is absent and `BLOCKED_PGVECTOR`. M0-17 is not frozen. No live database integration test was executed for this note. .NET remains SDK 10.0.401 and `net10.0`.
