# Schema change submission

Dev1 owns `BuildZyncDbContext`, `src/BuildZync.Infrastructure/Persistence/Migrations`, and `BuildZyncDbContextModelSnapshot`. There is one migration history.

## Dev2 may submit

- A domain entity proposal.
- An EF configuration proposal.
- Persistence tests for the feature.
- A schema impact note.

## Dev2 does not

- Add a second `DbContext`.
- Add or edit a migration.
- Edit the model snapshot.
- Merge a migration into the canonical history.

## Required proposal fields

- Source requirement and feature or module owner.
- Proposed entities, table names, columns, nullability, and PostgreSQL types.
- Foreign keys and delete behavior.
- Indexes and uniqueness, including any partial predicate.
- Tenant and project access implications.
- Monetary and concurrency implications.
- Proposed `DbContext` model change. The proposal may include an entity and configuration. It must not include a second context, a migration, or a snapshot.
- Schema compatibility impact and the migration that the change must follow.
- Test evidence.
- Open assumptions and the decision needed before Dev1 can approve the physical change.

If the relevant contract or policy is `OPEN_POLICY` or `FEATURE_GATED`, keep the proposal isolated. Do not generate a migration for it.

A synthetic example is in `docs/database/examples/dev2-schema-change-example.md`. It is not an approved schema change.

## Dev1 review

1. Compare the proposal with database v3.2 and the current snapshot.
2. Reject a second snapshot, a duplicate `Project` or `User` mapping, or a hand-edited historical migration.
3. Generate the next ordered migration only after the model batch is reviewed.
4. Apply that migration only to an explicitly approved disposable database. Never point that command at `buildzync_dev` unless Dev1 has approved that target in writing.
5. Record the migration id and test output before Dev2 consumes the schema.

## Current chain

- `20261119093531_InitialIdentityOrganisationProject`
- `20261119144426_AddIdentityAuthenticationFoundation`

Do not regenerate these ids. B1 `Up` adds the identity-foundation tables. B1 `Down` drops those five tables and does not drop `users`, `organisations`, or `projects`. Rolling back B0 drops those three tables and requires a separate data-loss approval.
