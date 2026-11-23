# M1-01 OIDC attempt persistence gap

Status: proposal only. No entity, EF mapping, migration, or snapshot change is included.

## Source requirement

M1-01 needs a one-time Google login attempt with independent server-side state, nonce, audience, client platform, requested category, expiry, consumption, and proof replay. API v2.4 types `GoogleAttemptRequest`, `GoogleAttemptReceipt`, `GoogleIdTokenProof`, and `GoogleExchangeRequest`. Authentication contract BZ-CONTRACT-AUTH-001 and backend architecture section 7.2 require those checks before any BuildZync session.

Owner: Dev1.

## Why the current tables are not used

`auth_challenges` is specified for MFA, password reset, and email verification. It has one `secret_hash` plus purpose, expiry, and consumption. It has no separate state, nonce, audience, platform, category, or proof fingerprint. Putting an OIDC attempt into that row would collapse independent checks into one hash and would invent a purpose value the dictionary does not list.

`auth_sessions` stores rotatable BuildZync refresh sessions. An OIDC attempt is not a session.

`user_external_identities` stores a permanent issuer plus subject link. It is not an attempt.

## Proposed design — NOT APPROVED

**Status: PROPOSED, NOT APPROVED.** This section recommends a dedicated short-lived attempt store. It does not authorize a table, an EF entity, a migration, or a change to `BuildZyncDbContext`.

Do not extend `auth_challenges`. Its single `secret_hash` cannot keep state, nonce, audience, platform, category, and proof replay independent, and its documented purposes do not include a Google login attempt.

Proposed table name, for a later review only: `oidc_login_attempts`. It must follow migration `20261121023814_AddOptionalModelLineage` and must not rewrite B0–B14.

| Proposed column | Proposed type | Rule |
|---|---|---|
| `id` | `varchar(64)` | Primary key. Opaque attempt id. |
| `state_hash` | `char(64)` | SHA-256 of the server state. Never store the raw state. |
| `nonce_hash` | `char(64)` | SHA-256 of the server nonce. Never store the raw nonce. |
| `audience` | `varchar(255)` | Expected Google client audience for this attempt. Not a client secret. |
| `client_platform` | `varchar(32)` | `FlutterOwner` or `AngularContractor` only. |
| `requested_category` | `varchar(32)` | `OWNER` or `CONTRACTOR_PM` only. |
| `code_challenge` | `varchar(128)` null | Reserved for a later PKCE approval. Unused until then. Never store `code_verifier`. |
| `expires_at` | `timestamptz` | Attempt deadline. The approved lifetime is still open. |
| `consumed_at` | `timestamptz` null | Set by the single winning consume. |
| `proof_fingerprint` | `char(64)` null | SHA-256 of the accepted proof. Unique when present. |
| `onboarding_ticket_hash` | `char(64)` null | Hash of a later onboarding ticket. The ticket is not a session. |
| `created_at` | `timestamptz` | Insert time. |

No Google ID token, authorization code, refresh token, client secret, or raw nonce is stored. No monetary column. No project-access grant. No foreign key to `users` is required, because the attempt exists before an account does. If a later review adds `user_id`, delete behavior stays `ON DELETE NO ACTION`.

Consumption must be one atomic update: set `consumed_at` only where `id` matches, `consumed_at` is null, and `expires_at` is still in the future. Exactly one database row may win. A second application instance must observe the consumed row and reject the replay. `proof_fingerprint` must be unique when not null so the same proof cannot succeed on another attempt.

Cleanup may delete rows that are consumed or expired. The retention grace after expiry is **not approved**. Do not choose a number of days in this proposal. After consumption, raw proof material must not remain in the row.

The onboarding ticket, if persisted later, is a separate single-use value. Its hash may point at this attempt. It expires no later than the attempt, it is not a BuildZync JWT, and it does not verify an organisation or grant project access.

Authorization-code plus PKCE stays disabled. The nullable `code_challenge` column is only a place for that future approval. Exchange must keep rejecting code proofs until the redirect allowlist and PKCE rules are approved.

Until this design is approved, attempt state stays in the caller-supplied `IOidcLoginAttemptStore` test double. That store is not registered in production DI. Redirect allowlist and access-token lifetime remain separate open decisions. This note does not choose a production TTL.

## Impact if later approved

- No monetary columns.
- No project-access grant.
- Delete behavior for a future user foreign key remains the approved `ON DELETE NO ACTION` default unless a later review says otherwise.
- The change must not rewrite B0–B14 or add a second `DbContext`.
