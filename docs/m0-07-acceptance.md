# M0-07 database-change governance evidence

This note records source-backed evidence for Jira BZSTD-16 / M0-07. It does not mark the issue Done, accept M0, freeze M0-17, or approve a schema change.

Authoritative planning line: BuildZync 9 Milestones Final v1.0, task M0-07. Database ownership is also stated in Second Brain `03_contracts/database/database_contract.md`: Dev1 coordinates the ordered EF migrations, and Dev2 submits a schema request. Shared API v2.4 remains a design reference. BZSTD-16 asks for competing-snapshot rejection and a clean rebuild after an accepted Dev2 proposal. The second item was not run because no proposal is approved.

## VERIFIED

- `BuildZync.Infrastructure/Persistence/BuildZyncDbContext.cs` is the one `DbContext` declaration found by the source scan.
- `BuildZyncPersistenceRegistration.AddBuildZyncPersistence` registers that context once and throws on a second registration. `Program.cs` does not call `Database.Migrate`.
- The Infrastructure `Migrations` directory is the only migration directory. It contains 16 `*.cs` migration sources, excluding `*.Designer.cs` and `BuildZyncDbContextModelSnapshot.cs`, with unique ordinal ids from `20261119093531_InitialIdentityOrganisationProject` through `20261121023814_AddOptionalModelLineage`.
- The same directory contains one `*ModelSnapshot.cs`. Its `b.ToTable(` count is 97. `company_ai_doc_chunks` is absent.
- `SchemaChangeGovernance` rejects a temporary duplicate migration id, a second `*ModelSnapshot.cs`, and a second `Migrations` directory. Those fixtures are outside the repository.
- CRLF and LF copies of the same migration text compare equal. A changed migration id does not.
- `docs/database/proposals/SAMPLE-m0-07-external-vendor-behavior.md` is `SAMPLE`, `NOT APPROVED`, and `NOT APPLIED`. The reader returns `MayGenerateMigration = false` for that file and for a fixture that claims `APPROVED` and `APPLIED`.
- `ExternalVendorBehavior.Id` and `ExternalPurchaseOrderBehavior.Id` are `Guid`. The canonical `ExternalVendor.Id` and `ExternalPurchaseOrder.Id` are `string`. No mapping was added.

## PARTIAL

- `.github/workflows/backend-ci.yml` restores, builds, and tests on pull requests and on pushes to `dev1` and `develop`. It does not name `dev-01`. The workflow does not connect to a database. This local run is not hosted CI.
- `docs/database/migration-baseline.md` and `docs/database/migration-proposal.md` still say the later migration slices are uncommitted and that the Dev1–Dev2 develop merge is pending. Those sentences describe the 21 November 2026 record. The current `dev-01` HEAD contains the 16 migration pairs. Those older notes were not rewritten here.
- A local restore and build of this worktree is source evidence. It is not a clean checkout on another machine and not a rebuild after an accepted schema proposal.

## NOT_RUN

- PostgreSQL was not contacted. No migration was generated, replayed, or applied. `buildzync_dev` and `buildzync_migration_test` were not used.
- No approved Dev2 proposal exists, so the requested clean rebuild after an accepted proposal was not run.
- DB-AT-01 and DB-AT-02 were not executed.
- Hosted GitHub CI was not run for this change.

## BLOCKED / OPEN

- B13 `company_ai_doc_chunks` remains `BLOCKED_PGVECTOR` in `docs/database/v32-model-manifest.json`.
- Dev2 `*Behavior` Guid identifiers are not approved as replacements for canonical string ids.
- M0-17 shared contract freeze is open.
- Anonymous Dev2 `/v1/active` and `/v1/admin` skeleton routes remain a security blocker. This governance check does not authorize them.
- M1 Google login, session issuance, and Admin MFA delivery are outside this evidence.
- Tax, rounding, retention, activation, and `UNIQUE(invite,file)` / `UNIQUE(PO,item_code)` remain unresolved and were not decided here.
