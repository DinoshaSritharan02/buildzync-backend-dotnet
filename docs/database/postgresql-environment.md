# PostgreSQL environment

This note records the local setup contract for Dev1. It does not install software and it does not change a database.

## Connection

- The API reads `ConnectionStrings:BuildZyncDb`.
- Set that value with `dotnet user-secrets` in `src/BuildZync.Api`, or with an environment variable.
- `appsettings.json` and `appsettings.Development.json` must not contain the connection string or password.
- User-secrets files stay outside the repository. `.env` is ignored.

## Databases

- `buildzync_dev` is the development database. Do not reset or drop it from an unattended script.
- `buildzync_migration_test` is the migration-test database.
- `buildzync_m0_fresh_test` is the disposable database. The current verified chain is 16 migrations and 97 application tables. Do not use it as the application default. Do not treat that chain as deployed to `buildzync_dev` or production.

A read-only catalog check on 20 November 2026 connected to `buildzync_m0_fresh_test` as `buildzync_app` and reported PostgreSQL `18.7`. The same check saw all three database names in `pg_database`. It did not modify any database. A later read-only check on 21 November 2026 confirmed the 16-migration, 97-table inventory on that same disposable database. Protected databases were not modified.

## PostgreSQL and pgvector

- The database contract requires PostgreSQL 16 or newer.
- pgvector is not referenced by the EF model. Embedding width remains `OPEN_POLICY`.
- Do not run `CREATE EXTENSION vector` until that decision is approved.
- `scripts/check-pgvector.ps1 -DatabaseName <allowed-name>` is read-only. It accepts only `buildzync_m0_fresh_test`, `buildzync_dev`, or `buildzync_migration_test`.
- Exit `0` means the `vector` extension is enabled. Exit `10` means it is available but not enabled. Exit `11` means it is not available on the server. Exit `4` means the connection failed. The script does not print the connection string.
- The 20 November 2026 check returned exit `11`: pgvector is unavailable. The server does not list `vector` in `pg_available_extensions`. Installing the PostgreSQL 18 pgvector package, and then enabling the extension, both require a separate approval.

## CI

`.github/workflows/backend-ci.yml` restores, builds, and tests the solution. It does not connect to a BuildZync database. The workflow file is present locally and has not been run by GitHub.

## Health

- `GET /health` reports process health and does not open PostgreSQL.
- `GET /health/db` is mapped only when the host environment is Development. A failed connection returns HTTP 503 and does not include the connection string or exception text.
