# M1 session and MFA schema gaps

**Status: PENDING_APPROVAL.** This note does not authorize an entity change, a migration, or a database write.

## What the current 16-migration model already stores

- `auth_sessions` stores a refresh-token hash, family id, expiry, and revocation. That is enough for rotation and reuse detection by revoking the presented row and inserting the successor in the same family.
- `users.token_version` is the account-level invalidation counter. It does not need a new session column for the current check.
- `auth_challenges` stores one secret hash, purpose, attempt count, expiry, and consumption. The rules in this change use purpose `MFA` and `PasswordReset` against that shape.
- `users` has `mfa_enabled` and no TOTP enrollment secret, backup-code hash, or recovery-factor table.

## Gap that stays blocked

A production TOTP or backup-code factor needs a reviewed secret store. That store is not in the current snapshot. Do not hide enrollment material in `auth_challenges.secret_hash` or `users.password_hash`.

OIDC attempt persistence remains the separate proposal `2026-11-21-m1-01-oidc-attempt-persistence.md`, which is PROPOSED, NOT APPROVED.

No migration is generated here. B0–B14 and `company_ai_doc_chunks` stay unchanged.
