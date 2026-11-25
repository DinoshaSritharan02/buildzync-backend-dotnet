# M1-02 session-family expiry and limits — schema proposal

**Status: PROPOSED — canonical schema owner review required.** This proposal does not authorize changing the EF model, generating a migration, or writing to a database. Dev1 remains the sole coordinator of the canonical schema and ordered migrations.

## Verified current mapping

`src/BuildZync.Domain/Modules/Identity/AuthSession.cs` and `src/BuildZync.Infrastructure/Persistence/Configurations/AuthSessionConfiguration.cs` map `auth_sessions` with `id`, `user_id`, `refresh_token_hash`, `family_id`, `created_at`, `expires_at`, `last_used_at`, `revoked_at`, and `client_label`. `refresh_token_hash` has a unique index. `expires_at` is a per-row expiry. There is no immutable family deadline. The canonical `BuildZyncDbContext` is already used.

## Minimal proposed model change

Add `FamilyExpiresAt` (`DateTimeOffset`, non-null after backfill), column `family_expires_at timestamptz NOT NULL`.

- `ExpiresAt` remains the current refresh credential's idle expiry.
- `FamilyExpiresAt` is assigned once when a family is created and copied unchanged to every rotated row in that family.
- Every effective expiry is `min(now + approved idle duration, FamilyExpiresAt)`.
- Rotation rejects if either the presented row's idle expiry or family deadline has passed.
- Existing Admin vs standard family durations are derived from the canonical `users.account_category`, not request data.
- Session-family counting is `COUNT(DISTINCT family_id)` for that canonical user where a row is unrevoked, idle-unexpired, and family-unexpired. Refresh rows are not separate sessions.

No client-selected user ID or account category is used to scope issuance, refresh, listing or revocation. Current-session operations use `sub` and `sid` from a verified BuildZync access token.

## Proposed indexes and constraints

Retain the existing unique `refresh_token_hash` index and User FK. Add:

1. B-tree `(user_id, family_id, revoked_at, expires_at, family_expires_at)` for current-user active-family lookup/count/list.
2. B-tree `(family_id, revoked_at)` for family revocation, with update predicates additionally scoped by canonical user ID where available.
3. Check constraint `expires_at <= family_expires_at` after backfill and after all write paths obey the invariant.

The exact index order and whether a partial active-row index is preferable must be checked against PostgreSQL 19 query plans before final approval. Do not use a partial index that hides rows needed for replay or audit handling.

## Session-limit concurrency

At family creation, serialize issuance per canonical user inside the same transaction as the active-family count and insert. A proposed implementation is to lock the canonical `users` row (`SELECT ... FOR UPDATE`) and then count distinct active families before insertion. Limits: 5 for Owner/Contractor/Supervisor; 2 for Admin. At the cap, reject issuance; do not silently revoke a device. Rotation does not create a new family and must preserve the existing family deadline. The exact locking implementation and isolation behavior require PostgreSQL concurrency tests.

## Additive migration and existing-row handling

After approval, use a new additive migration only. Do not edit historical migrations. Proposed rollout:

1. Add nullable `family_expires_at`.
2. Backfill each family using its earliest `created_at` across `(user_id, family_id)`, plus 30 days for standard accounts or 8 hours for Admin accounts, based on the canonical user's current category; where historical policy makes this inference unsafe, retain the row as blocked for review rather than granting a longer family.
3. Verify no nulls and no `expires_at > family_expires_at` rows.
4. Add the constraint and indexes, then make the column NOT NULL.
5. Deploy code that writes the field before enforcing the new read path.

This backfill could shorten an existing session and category changes may make current category an imperfect proxy for original session type. The schema owner must approve the exact legacy-row rule and rollout order before a migration is generated.

## Acceptance tests required after approval

- Idle expiry advances on successful rotation but never past the immutable family deadline.
- Owner/Contractor/Supervisor and Admin durations use the approved category values.
- A user at the family cap is denied a new family; another user's family is never counted or revoked.
- Two concurrent family creations for one user cannot exceed the limit.
- Rotation preserves family ID and deadline; concurrent refresh has one successful consumer.
- Reuse revokes only the affected user's family.
- Current-family sign-out and revoke-other-sessions preserve/target exactly the specified families.
- Protected-request resolver rejects idle-expired, family-expired, revoked and suspended state.
- Migration tests cover existing-row backfill, constraint, indexes, and rollback behavior in an isolated authorized PostgreSQL test database.

## Current implementation boundary

The current `SessionManagementRules` and EF workspace can list/revoke rows using `ExpiresAt`, but do not claim D02 absolute family expiry or family limits. No migration was created and no PostgreSQL session write was run for this proposal.
