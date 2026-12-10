# PostgreSQL and pgvector development environment

This guide describes the local BuildZync backend database prerequisites and safe M0-02 checks. It does not authorize changing an existing database. M0-02 acceptance requires fresh authenticated database connectivity, extension checks, reproducible setup and evidence that credentials are not exposed.

## M0-04 migration acceptance boundary

M0-04 uses a **different**, exact-name, newly authorized test database: `buildzync_m004_migration_acceptance_20261125_4d9c6a` on `127.0.0.1:5432`. It must not reuse or modify `buildzync_m002_pgvector_sandbox` or another developer database. On 2026-11-25, authenticated read-only preflight confirmed PostgreSQL 19.0, CREATE DATABASE privilege and that the exact target did not exist. Under the user's conditional authorization, the new database was created from `template0` with UTF8; zero user tables and absent EF history were confirmed before migration. Never place a password in a command line or source file.

The opt-in `tests/BuildZync.IntegrationTests/M004MigrationAcceptanceTests.cs` requires `BUILDZYNC_M004_APPROVED_DATABASE` equal to the exact name above and `BUILDZYNC_M004_MIGRATION_CONNECTION_STRING` configured through an approved secure mechanism. Normal test runs skip its two opt-in cases. The fresh case passed once: 17 migrations from zero, 17 exact history rows, 98 application tables, representative PostgreSQL constraints, and no-op repeat. The separate read-only case passed with complete mapped table/column/nullability parity against PostgreSQL catalogs. An independent EF update applied no migrations; a before/after catalog fingerprint remained unchanged. The test does not create, reset or drop a database, and the migrated target is retained for review rather than rerun as fresh. The complete M0-04 procedure and evidence are recorded in `buildzync-second-brain/08_team_coordination/milestones/M0-04_PostgreSQL_EF_Core_Migration_End_to_End_Implementation_and_Acceptance.md` on its isolated documentation branch.

### Latest Live Acceptance Update (`2026-11-29`, PostgreSQL `18.7`)

- Superseding the 2026-11-25 17-migration record above, `M0-04` and `M8-05` live PostgreSQL `18.7` rehearsals executed against `buildzync_m004_fresh_20261128` (`1` passed, `19` migrations, `99` tables, `Development` `/health/db` HTTP `200`), `buildzync_m004_upgrade_20261128` (`17 -> 19`, `18` passed, sentinel row preserved), and custom-format `pg_dump` -> `pg_restore` into `buildzync_m805_restore_20261129` (`431,483` bytes, SHA-256 `1654D621DC09C4E1E254A552B51A90ED8569EAC336F98DD595E0249EF9F63084`, `19` migrations, `99` tables, `294` FKs, sentinel row `1`).
- Full status breakdown (`LIVE VERIFIED` vs `OFFLINE VERIFIED` vs `NOT RUN` vs `STILL REQUIRES SIGN-OFF`) and `scripts/rehearse-m004-m805.ps1` / `M004MigrationAcceptanceTests.ValidateTarget` hardening details are recorded in [docs/m8-release-runbook-and-evidence.md](../m8-release-runbook-and-evidence.md).

### Fresh-target guard and partial migration recovery

Before its first migration write, the opt-in fresh test checks PostgreSQL catalogs, not only `information_schema.tables`. The permitted baseline is the built-in catalogs, `information_schema`, the empty `public` schema and the optional built-in `plpgsql` extension. It rejects extra non-temporary schemas, enabled extensions other than `plpgsql`, public relations (tables, partitioned tables, views, materialized views, foreign tables and sequences), functions/procedures, user types/domains, operators, collations, conversions, operator classes/families, text-search objects, large objects, publications, replication origins, subscriptions, foreign-data wrappers/servers, and therefore any `public.__EFMigrationsHistory` table. It reports object category and identity, does not clean anything, and refuses to call the migration delegate. The catalog classifier has 34 database-free regression cases; it was not run against the retained database during this fix.

EF Core migrations may commit separately. If an update fails, the test reads migration history only to report what can be established and emits `PARTIALLY_APPLIED - MANUAL REVIEW REQUIRED` when one or more migration IDs are confirmed, `MIGRATION_FAILED - MANUAL REVIEW REQUIRED` when history was read and is empty, or `MIGRATION_STATE_UNKNOWN - MANUAL REVIEW REQUIRED` when history cannot be read. It records the exact database identity, last confirmed migration (or that it could not be determined) and exception type only; it does not log exception text or connection details. Stop immediately. Do not retry, edit `__EFMigrationsHistory`, drop/reset/clean the target, or regard it as fresh. An authorized operator may use read-only `SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"` and PostgreSQL catalog inspection to preserve evidence. Request review and a separately authorized, nonexisting isolated target for another rehearsal; never silently reuse a partially or fully migrated database. Failures during post-migration assertions likewise leave a used target that is not fresh.

## Supported stack

- PostgreSQL 16 or newer. The current Windows 11 workstation uses PostgreSQL 19.0 on local port 5432. Binary versions are CODEX_VERIFIED; the authenticated server version is USER_VERIFIED through pgAdmin as reported on 24 November 2026.
- .NET 10. The repository `global.json` requests SDK 10.0.401 and allows the latest feature-band patch; verify the effective SDK with `dotnet --version` from this repository.
- EF Core Design 10.0.3 and `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3 are referenced by the current backend project. Do not add pgvector EF integration just to verify the server extension.
- pgvector is optional for the current EF model. Use a stable upstream release built for the exact PostgreSQL major version. The audited upstream release was 0.8.7; do not copy extension binaries between PostgreSQL major versions.

## Verify the local PostgreSQL installation

Use explicit paths when more than one PostgreSQL major version is installed. These commands inspect local tools and service readiness; they do not authenticate to SQL or change a database.

```powershell
$pgRoot = 'C:\Program Files\PostgreSQL\19'
& "$pgRoot\bin\postgres.exe" --version
& "$pgRoot\bin\psql.exe" --version
& "$pgRoot\bin\pg_config.exe" --version
& "$pgRoot\bin\pg_config.exe" --bindir
& "$pgRoot\bin\pg_config.exe" --includedir-server
& "$pgRoot\bin\pg_isready.exe" -h 127.0.0.1 -p 5432
Get-Service -Name 'postgresql-x64-19' | Select-Object Name, Status, StartType
```

`pg_isready` proves only that a server accepts connection attempts. It does not prove successful authentication, the server version, or database identity. Obtain those from an authenticated SQL session to the approved sandbox.

For a native Windows pgvector build, verify that the matching PostgreSQL server headers (including `include\server\postgres.h`), x64 Visual Studio C++ tools, `nmake.exe`, and `cl.exe` are present. Build with the exact PostgreSQL installation selected. `nmake install` writes into PostgreSQL installation directories and therefore needs administrator authorization. Docker is optional and is not a prerequisite for the native Windows environment.

## Secrets and connection configuration

- The API reads `ConnectionStrings:BuildZyncDb`. Keep the value in .NET User Secrets or a protected environment/secret manager; never add it to either committed `appsettings` file.
- The diagnostic uses only the password named by `BUILDZYNC_SANDBOX_PASSWORD`, plus explicit `-UserName`, host and port. Set the variable in a protected local shell/session. Never pass the password on the command line or print the environment variable.
- Do not use `PGHOST`, `PGHOSTADDR`, `PGDATABASE`, `PGUSER`, `PGSERVICE`, `PGSERVICEFILE` or `PGOPTIONS` while running the diagnostic; it rejects these defaults to prevent redirecting a connection.
- `.env`, User Secrets files and local secret overrides must remain untracked. Confirm with `git status` and a secret scanner before handoff.

For API local development, configure the `BuildZyncDb` user-secret key on the API project or set `ConnectionStrings__BuildZyncDb` in the process environment. Supply a local disposable database connection only. Confirm that the secret targets the intended sandbox before starting the API.

## Supported stack

- PostgreSQL 16 or newer. The current Windows 11 workstation uses PostgreSQL 19.0 on local port 5432. Binary versions are CODEX_VERIFIED; the authenticated server version is USER_VERIFIED through pgAdmin as reported on 24 November 2026.
- .NET 10. The repository `global.json` requests SDK 10.0.401 and allows the latest feature-band patch; verify the effective SDK with `dotnet --version` from this repository.
- EF Core Design 10.0.3 and `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3 are referenced by the current backend project. Do not add pgvector EF integration just to verify the server extension.
- pgvector is optional for the current EF model. Use a stable upstream release built for the exact PostgreSQL major version. The audited upstream release was 0.8.7; do not copy extension binaries between PostgreSQL major versions.

## Verify the local PostgreSQL installation

Use explicit paths when more than one PostgreSQL major version is installed. These commands inspect local tools and service readiness; they do not authenticate to SQL or change a database.

```powershell
$pgRoot = 'C:\Program Files\PostgreSQL\19'
& "$pgRoot\bin\postgres.exe" --version
& "$pgRoot\bin\psql.exe" --version
& "$pgRoot\bin\pg_config.exe" --version
& "$pgRoot\bin\pg_config.exe" --bindir
& "$pgRoot\bin\pg_config.exe" --includedir-server
& "$pgRoot\bin\pg_isready.exe" -h 127.0.0.1 -p 5432
Get-Service -Name 'postgresql-x64-19' | Select-Object Name, Status, StartType
```

`pg_isready` proves only that a server accepts connection attempts. It does not prove successful authentication, the server version, or database identity. Obtain those from an authenticated SQL session to the approved sandbox.

For a native Windows pgvector build, verify that the matching PostgreSQL server headers (including `include\server\postgres.h`), x64 Visual Studio C++ tools, `nmake.exe`, and `cl.exe` are present. Build with the exact PostgreSQL installation selected. `nmake install` writes into PostgreSQL installation directories and therefore needs administrator authorization. Docker is optional and is not a prerequisite for the native Windows environment.

## Secrets and connection configuration

- The API reads `ConnectionStrings:BuildZyncDb`. Keep the value in .NET User Secrets or a protected environment/secret manager; never add it to either committed `appsettings` file.
- The diagnostic uses only the password named by `BUILDZYNC_SANDBOX_PASSWORD`, plus explicit `-UserName`, host and port. Set the variable in a protected local shell/session. Never pass the password on the command line or print the environment variable.
- Do not use `PGHOST`, `PGHOSTADDR`, `PGDATABASE`, `PGUSER`, `PGSERVICE`, `PGSERVICEFILE` or `PGOPTIONS` while running the diagnostic; it rejects these defaults to prevent redirecting a connection.
- `.env`, User Secrets files and local secret overrides must remain untracked. Confirm with `git status` and a secret scanner before handoff.

For API local development, configure the `BuildZyncDb` user-secret key on the API project or set `ConnectionStrings__BuildZyncDb` in the process environment. Supply a local disposable database connection only. Confirm that the secret targets the intended sandbox before starting the API.

## Disposable M0-02 sandbox

The reserved database name is `buildzync_m002_pgvector_sandbox`. It is not a credential and does not by itself prove that an existing database is disposable. Before provisioning, confirm the server is the local PostgreSQL instance, query that exact name for existence and active sessions, verify no application owns it, and verify the connecting role has the required privilege. If any check is uncertain, stop. Never drop or overwrite the target.

The diagnostic is read-only. It requires the exact sandbox name and `-ConfirmDisposableSandbox`; it rejects `postgres`, `template0`, `template1`, `buildzync_dev`, `buildzync_dev3_local`, and `buildzync_migration_test`, as well as nonlocal hosts. It does not create databases, install/enable extensions, run EF migrations, or modify schema.

Example, after the sandbox has independently been provisioned and its credentials are set safely:

```powershell
.\scripts\check-pgvector.ps1 `
  -DatabaseName buildzync_m002_pgvector_sandbox `
  -ConfirmDisposableSandbox `
  -ServerHost 127.0.0.1 -Port 5432 `
  -UserName buildzync_app
```

The result reports authenticated server/database/role identity and extension availability, default, available-installed and enabled versions. The final status is classified `PASS`, `PENDING`, `BLOCKED` or `FAIL`; `RESULT` gives the detailed state. With no database argument, local discovery also prints `STATUS=LOCAL_TOOLS_FOUND` and does not connect. Exit codes are stable: `0` enabled; `2` safe usage/confirmation required; `3` target denied; `4` configuration/tools missing; `5` connection/response failure; `6` unexpected database; `7` unsupported server; `8` psql/server major mismatch; `11` extension available but not enabled; `12` extension unavailable.

### Tool selection and response validation

`-PostgresRoot` names one installation, for example `C:\Program Files\PostgreSQL\19`, rather than its parent directory. It is exclusive: only `bin\pg_config.exe` and `bin\psql.exe` under that root may be selected. Empty, nonexistent, invalid or incomplete roots return `POSTGRES_TOOLS_NOT_FOUND` (exit 4), even if another valid installation is on PATH. Explicit executable overrides must belong to the same selected bin directory; `-PsqlPath` alone pins its sibling `pg_config.exe`. Command/batch wrappers are not supported executables.

Without an explicit root or executable override, discovery checks `pg_config.exe` on PATH and version directories under the standard PostgreSQL Program Files locations, then selects the highest supported major with matching sibling tools. PostgreSQL 16+ is required. The later SQL check rejects a client/server major mismatch with exit 8; it does not reconnect using another client or target.

The supported stable Windows version fields are exactly `PostgreSQL 19.0` from `pg_config --version`, `psql (PostgreSQL) 19.0` from `psql --version`, and `19.0` from SQL `current_setting('server_version')`, with other supported major/minor numbers in the same forms. Tool line endings are removed; arbitrary prefixes, suffixes, prerelease/vendor tokens and extra version components are rejected. Numeric components use bounded parsing, so overflow is a controlled failure. Malformed tool output returns exit 4; malformed SQL output returns `MALFORMED_RESPONSE` (exit 5). Extension version fields must be empty where appropriate or use three numeric components, such as `0.8.7`.

The psql invocation includes `-X`, `-w`, `-v ON_ERROR_STOP=1`, explicit host/port/role/database and controlled result formatting. Its fixed catalog SELECT is sent through stdin. It does not load psql startup files, prompt for a password, run migrations or mutate any database. Failed-process output is withheld, and a successful response containing the configured credential is rejected before printing fields.

The regression suite uses temporary compiled executable doubles with no database client library. Each child records its actual executable, arguments and SQL stdin, and rejects any mismatch before returning a configured response. Negative tests alter only temporary diagnostic copies to remove safety flags, change connection arguments, inject unexpected/mutating SQL or omit stdin. The entire runner owns and validates its temporary directory before cleanup. It never contacts the live sandbox.

## pgvector installation and enablement

1. Select a stable upstream pgvector version and confirm it supports the exact PostgreSQL major version and Windows toolchain.
2. Obtain the official source tag and verify its provenance before building. Do not download or copy prebuilt binaries from an unverified source.
3. Build against the selected `PGROOT` with x64 Native Tools and `nmake`.
4. Request administrator authorization before installing into the PostgreSQL `lib` and `share\extension` directories. Do not elevate silently.
5. Verify `vector.control` and the matching extension SQL file in that server's `share\extension` directory and `vector.dll` in its `lib` directory.
6. Check `pg_available_extensions` in the approved sandbox. If enabling pgvector is separately approved, run `CREATE EXTENSION vector` only in that sandbox, then verify `pg_extension`, the `vector` type and a temporary vector operation. Never enable it in a protected or shared database as part of M0-02 setup.

The M0-02 environment check does not choose an embedding provider or dimension. `vector(1536)`, the `company_ai_doc_chunks` table and its index remain downstream schema decisions; do not create that table or generate a migration from this setup guide.

### Reproduce the verified native Windows build

Prerequisites are PostgreSQL 19 x64 with server headers, Visual Studio 2026 (18) C++ x64 Build Tools, and Windows SDK 10.0.26100.0. Open the x64 Native Tools Command Prompt and verify `where cl`, `where nmake`, and `%WindowsSDKVersion%`. A missing `vcvarsall.bat`, compiler includes, or Windows SDK requires repairing the C++ workload before proceeding.

Run in a new source directory. These build commands do not install system files:

```cmd
set "PGROOT=C:\Program Files\PostgreSQL\19"
git clone --branch v0.8.7 --depth 1 https://github.com/pgvector/pgvector.git pgvector-m002
cd pgvector-m002
git rev-parse HEAD
```

Stop unless HEAD is exactly `f37c13f68b57d2c3472b2214fbcff699d6d34876`. This pins the official source; it is not a claim of a separately verified release signature. Then run:

```cmd
nmake /F Makefile.win
```

After administrator authorization, from the same x64 build environment, run `nmake /F Makefile.win install`. Verify `lib\vector.dll`, `share\extension\vector.control`, and `share\extension\vector--0.8.7.sql` below the selected PGROOT. The control file should name default version 0.8.7. Never copy PostgreSQL 18 extension binaries into PostgreSQL 19. Docker remains optional.

For a fresh machine, an authorized local database administrator must first check that the exact sandbox name does not exist, is not used by any application configuration, and belongs on the local development instance. Create it only after those checks, using a dedicated least-privilege application role for routine testing. Never drop or overwrite an existing target. pgAdmin verification below used the administrative `postgres` role; that does not establish a least-privilege application role.

In pgAdmin connected explicitly to `buildzync_m002_pgvector_sandbox`, first verify identity:

```sql
SELECT current_database(), current_user, current_setting('server_version');
```

Stop unless the database and local server are the approved sandbox. Check availability and activation:

```sql
SELECT name, default_version, installed_version
FROM pg_available_extensions WHERE name = 'vector';
SELECT extname, extversion FROM pg_extension WHERE extname = 'vector';
```

On that confirmed sandbox only, an authorized administrator may run `CREATE EXTENSION IF NOT EXISTS vector;`, then repeat the extension query. A minimal read-only functionality check is:

```sql
SELECT '[1,2,3]'::vector <-> '[4,5,6]'::vector AS l2_distance;
```

Expected distance: `5.196152422706632`. These three-dimensional literals are an extension smoke test and do not approve a business embedding dimension. No persistent table is needed. Use existing secure authentication; never copy pgAdmin passwords into scripts or logs.

## Build, migration and test checks

Run from `buildzync-backend-dotnet`:

```powershell
dotnet --version
dotnet restore BuildZync.sln
dotnet build BuildZync.sln --no-restore
dotnet test BuildZync.sln --no-build --no-restore --verbosity minimal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\check-pgvector.Tests.ps1
```

The migration chain currently has 17 source migrations; migration replay is not needed for the read-only M0-02 extension diagnostic. If a separate acceptance run requires a fresh migration replay, use only a verified disposable database and record the target identity before applying migrations. Never point test harnesses at existing developer, staging or production databases.

## Troubleshooting

| Symptom | Safe check or action |
|---|---|
| Service stopped | `Get-Service postgresql-x64-19`; request the workstation administrator to start it if needed. |
| Connection refused | Check the explicit host/port and `pg_isready`; do not infer SQL authentication from readiness. |
| Wrong PostgreSQL client | Select matching `pg_config.exe` and `psql.exe`; the diagnostic rejects server/client major mismatch. |
| PostgreSQL below 16 | Install/use an approved supported major version; this diagnostic will not connect using an unsupported client. |
| Missing `vector.control` or `vector.dll` | Extension files are not installed for that PostgreSQL major. Build/install from a verified compatible source with administrator approval. |
| Missing headers/compiler/nmake | Install the matching PostgreSQL development headers and Visual Studio C++ build tools through the approved workstation process. |
| Permission denied during extension install | Stop; installing under Program Files requires administrator authorization. |
| Authentication failed | Verify the protected local secret and intended role. Never paste a password into a command or support log. |
| Extension unavailable | Check that files were installed for the server's exact major version and recheck `pg_available_extensions` on the sandbox. |
| Extension available but not enabled | It is not active in this database. Enable only after separate approval and only on the confirmed sandbox. |
| Invalid sandbox name or host denied | Use the exact approved local sandbox name and loopback host. Do not bypass the guard. |
| EF tooling/provider mismatch | Inspect `global.json`, package references and `dotnet --version`; do not install packages as part of the environment check. |
| Missing sandbox credentials | Configure the named environment variable in a protected shell or use the approved secret store; do not put credentials in source. |

## Final acceptance reconciliation - 24 November 2026

This section supersedes the earlier missing-toolchain, missing-extension, and missing-sandbox findings below. Evidence labels identify provenance: **CODEX_VERIFIED** means executed or inspected during the final verification run; **USER_VERIFIED** means the user's reported pgAdmin/terminal results, described by the user as supported by screenshots; **NOT_RUN** means Codex did not execute that check. The screenshots were not independently replayed as CLI tests.

| Check | Evidence and provenance |
|---|---|
| PostgreSQL installation and service | CODEX_VERIFIED: `psql --version` and `pg_config --version` report 19.0; `postgresql-x64-19` is Running/Automatic; readiness at loopback port 5432 exits 0. |
| OS and repaired build tools | USER_VERIFIED: Windows 11 and Visual Studio 2026 x64 C++/SDK 10.0.26100.0. CODEX_VERIFIED: `vcvarsall.bat` and SDK Windows.h now exist; the x64 environment resolves `cl` and `nmake`, and `nmake /NOLOGO /?` exits successfully. Codex did not rebuild pgvector in this final run. |
| Source and native build | USER_VERIFIED: official v0.8.7 at `f37c13f68b57d2c3472b2214fbcff699d6d34876` compiled using `nmake /F Makefile.win` against PostgreSQL 19 and was installed. The same source commit was independently resolved in the earlier implementation run. |
| Installed files | CODEX_VERIFIED: PostgreSQL 19 `vector.dll`, `vector.control`, and `vector--0.8.7.sql` exist; the control file declares default version 0.8.7. DLL SHA256 observed: `4B32F3054C8026F1E43B50470C5E8B1734C3F85FE64116EECDC38EF95F4580A9` (local fingerprint, not a vendor signature). |
| Sandbox and live server identity | USER_VERIFIED: pgAdmin authenticated as postgres to newly created `buildzync_m002_pgvector_sandbox`; SQL returned the exact database and PostgreSQL server 19.0. |
| Extension availability and activation | USER_VERIFIED: available version 0.8.7; `CREATE EXTENSION IF NOT EXISTS vector` succeeded only in the sandbox; `pg_extension` returned vector 0.8.7. |
| Functionality | USER_VERIFIED: the distance query above returned `5.196152422706632`. No Company AI Vault table was needed. |
| Independent CLI SQL | NOT_RUN: neither sandbox-specific username nor password is configured in this process. No credentials were requested or extracted from pgAdmin, User Secrets, or another application. |
| Diagnostic verification after P2 fixes | CODEX_VERIFIED: final suite 143 passed, 0 failed, 0 skipped (141 normal regression cases plus 2 saved-baseline comparisons). Default invocation detected PG19, made no connection, and exited 2. The tests use executable doubles and are not live SQL evidence. |
| Backend verification rerun | CODEX_VERIFIED: restore exit 0; build exit 0 with 0 warnings/errors; tests exit 0 with Domain 210 passed, Application 98 passed, Integration 119 passed/4 skipped: total 427 passed, 0 failed, 4 skipped. Restore required approved NuGet configuration access. The initial restricted test run had 15 Event Log access failures (412 passed, 15 failed, 4 skipped); the approved rerun passed. |
| Database tests and health | The four skipped M1 PostgreSQL tests require their own authorized `buildzync_m1_auth_test` connection variable, which is absent; they were not redirected to the M0-02 sandbox. Development database-health error redaction is covered by the passing suite. A successful live `/health/db` request and migration replay were NOT_RUN. |

### M0-02 acceptance matrix

The official milestone is `08_team_coordination/milestones/BuildZync_9_Milestones_Parallel_Developer_Tasks_and_Testing_v1.0_Final.md`, M0-02, owned by Dev1. Deliverable: "Provision PostgreSQL and pgvector development environments with local reproducible configuration, secrets placeholders and test database." Required evidence: "Fresh database connectivity, extension checks and no credential leakage."

| Criterion | Status | Evidence |
|---|---|---|
| PostgreSQL development environment | PASS | CODEX_VERIFIED service/client/readiness; USER_VERIFIED authenticated server 19.0. |
| pgvector development environment | PASS | CODEX_VERIFIED files/default version; USER_VERIFIED native build and installation. |
| Reproducible setup | PASS | Pinned source, PG19 build/install instructions, preconditions, secure configuration and verification commands recorded; USER_VERIFIED native procedure succeeded. A second clean-machine reproduction was NOT_RUN. |
| Externalized secrets/placeholders | PASS | CODEX_VERIFIED committed appsettings have no connection password; ignored local secrets and documented environment/User Secrets mechanisms. No credential values added. |
| Dedicated test database | PASS | USER_VERIFIED exact isolated M0-02 sandbox, created manually; no automatic reset/drop. |
| Fresh authenticated connectivity | PASS | USER_VERIFIED pgAdmin session and SQL identity; Codex CLI NOT_RUN. |
| Extension checks | PASS | USER_VERIFIED pg_available_extensions and pg_extension show 0.8.7. |
| Vector functionality | PASS | USER_VERIFIED distance result 5.196152422706632. |
| Diagnostic automation | PASS | CODEX_VERIFIED 143/143 executed cases, including strict versions/overflow, exclusive root selection, exact psql arguments/stdin, protected targets, parsing, exit codes and redaction. |
| Credential non-leakage | PASS | CODEX_VERIFIED source/configuration inspection and mocked output/error redaction. No real secrets read, requested or displayed during final verification. This does not claim an audit of pgAdmin's credential storage. |

**Verdict: M0-02 IMPLEMENTED AND ENVIRONMENT VERIFIED - MERGE/FORMAL ACCEPTANCE PENDING**, using the explicitly attributed combined evidence above. CLI authentication is optional follow-up evidence, not an unmet environment requirement where authenticated pgAdmin evidence is accepted. The backend changes remain local and uncommitted; no PR, merge, reviewer sign-off, or completed milestone entry is claimed. Dev1 remains accountable; actual implementation contributor is Dev3 temporarily acting as Dev1, assisted by Codex. The user performed the native install and sandbox SQL verification. Embedding model, vector dimension and B13 remain downstream decisions and do not block this environment milestone.

### Pre-commit P2 regression verification

P2-01 is resolved by complete-field, format-aware version validation and bounded integer parsing. P2-02 is resolved by exclusive installation-root selection and matching sibling tools. P2-03 is resolved by the executable mock's enforced argument/SQL contract and captured-input assertions. All eight temporary mutation checks rejected changed database/host/port, removed `-X` or `ON_ERROR_STOP=1`, altered/mutating SQL, and omitted stdin despite a configured success response.

The final command was the normal PowerShell suite with optional `-PreviousDiagnosticPath <saved-pre-fix-script.ps1>`: 143 passed, 0 failed, 0 skipped, exit 0. That option loads only function definitions from the saved task-local baseline. It reproduced the original malformed-version acceptance and invalid-root PATH fallback; the corresponding corrected-code checks passed. The first development run had one failing test caused by a duplicate `-UserName` argument in the test input; that fixture was fixed, an intermediate normal run passed 139/139, and the final run includes two additional identity/boolean checks plus the two baseline comparisons. The earlier 44/44 result is historical and is superseded by this expanded suite.

Backend verification was rerun: restore and build exited 0, build reported 0 warnings/errors, and tests passed 210 Domain + 98 Application + 119 Integration with 4 skipped, 0 failed (exit 0). Restore required approved NuGet configuration access and the test run used the previously established Windows Event Log access. No real PostgreSQL SQL, migration replay, system installation or Second Brain write occurred during this defect-fix task. The prepared Dev1 task-log patch remains unapplied. Code is ready for commit review; formal milestone review/merge acceptance is still pending.

## Historical implementation-run evidence (before manual repair)

Observed 24 November 2026 on branch `DEV01-M0-M1`: `postgresql-x64-19` is Running/Automatic; `sc qc` reports `pg_ctl.exe` under `C:\Program Files\PostgreSQL\19\bin` and data under that installation; `pg_isready` on `127.0.0.1:5432` accepts connections; `postgres`, `pg_ctl`, `psql` and `pg_config` report 19.0. PostgreSQL binaries are x64 (`PE machine 0x8664`) and `postgres.h` exists. The live server version is **NOT_VERIFIED** because the exact sandbox connection failed with `no password supplied`. `vector.control` and `vector.dll` are absent; catalog availability and enabled state are **NOT_VERIFIED**. A PostgreSQL User Secrets file check returned access denied, so no credential value was read or displayed. The Visual Studio 18 Community x64 `cl.exe` and `nmake.exe` files exist, but `vcvars64.bat` calls a missing `vcvarsall.bat`; `VsDevCmd.bat` did not configure `cl` on PATH, and no Windows Kits 10 include directory was found. The native build is **BLOCKED** pending a working Visual Studio C++/Windows SDK environment. No extension files were installed and no database was created or changed. The effective .NET SDK is 10.0.403 and `dotnet-ef` is 10.0.4; the repository pins 10.0.401 with feature-band roll-forward. Migration inventory is 17 source files and 17 designers, no duplicate IDs, and 98 tables in the snapshot; `company_ai_doc_chunks` remains absent.

The official pgvector [`v0.8.7` tag](https://github.com/pgvector/pgvector/tree/f37c13f68b57d2c3472b2214fbcff699d6d34876) resolved to commit `f37c13f68b57d2c3472b2214fbcff699d6d34876` and was cloned into a temporary directory for inspection. Upstream’s [Windows install instructions](https://github.com/pgvector/pgvector#installation-notes---windows) use the native Visual Studio tools and `nmake`; its [`Makefile.win`](https://github.com/pgvector/pgvector/blob/f37c13f68b57d2c3472b2214fbcff699d6d34876/Makefile.win) contains PostgreSQL 19-specific handling. The build did not start because Visual Studio environment setup failed. System-wide install remains pending administrator authorization. Docker is not installed.

`dotnet restore BuildZync.sln` succeeded after the sandbox denied access to the machine NuGet config and the command was rerun with approved access. `dotnet build BuildZync.sln --no-restore` succeeded with 0 warnings and 0 errors. The full test command passed 210 Domain + 98 Application + 119 Integration tests; 4 database acceptance tests were skipped because `BUILDZYNC_M1_AUTH_TEST_CONNECTION_STRING` was absent. The test command required approved Windows Event Log access because the sandbox first denied writes to `.NET Runtime`; the elevated rerun passed. The separate pgvector diagnostic suite passed 44/44 mocked tests. None of these results prove authenticated SQL connectivity or extension readiness. M0-02 remains **PARTIAL / BLOCKED**.
