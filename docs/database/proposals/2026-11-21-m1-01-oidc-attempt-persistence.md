# M1-01 OIDC attempt persistence gap

Status: proposal only. No entity, EF mapping, migration, or snapshot change is included.

## Source requirement

M1-01 needs a one-time Google login attempt with independent server-side state, nonce, audience, client platform, requested category, expiry, consumption, and proof replay. API v2.4 types `GoogleAttemptRequest`, `GoogleAttemptReceipt`, `GoogleIdTokenProof`, and `GoogleExchangeRequest`. Authentication contract BZ-CONTRACT-AUTH-001 and backend architecture section 7.2 require those checks before any BuildZync session.

Owner: Dev1.

## Why the current tables are not used

`auth_challenges` is specified for MFA, password reset, and email verification. It has one `secret_hash` plus purpose, expiry, and consumption. It has no separate state, nonce, audience, platform, category, or proof fingerprint. Putting an OIDC attempt into that row would collapse independent checks into one hash and would invent a purpose value the dictionary does not list.

`auth_sessions` stores rotatable BuildZync refresh sessions. An OIDC attempt is not a session.

`user_external_identities` stores a permanent issuer plus subject link. It is not an attempt.

## Decision needed before any physical change

Choose one approved store, then generate the next migration after `20261121023814_AddOptionalModelLineage`:

1. Extend `auth_challenges` with the missing attempt fields and an explicit purpose, or
2. Add a dedicated attempt table whose columns can store those fields separately.

Until that decision, M1-01 keeps attempt state in the caller-supplied `IOidcLoginAttemptStore` test double. That store is not registered in production DI.

Redirect allowlist, authorization-code plus PKCE, and access-token lifetime are separate open decisions. This note does not approve them and does not choose a production TTL.

## Impact if later approved

- No monetary columns.
- No project-access grant.
- Delete behavior for a future user foreign key remains the approved `ON DELETE NO ACTION` default unless a later review says otherwise.
- The change must not rewrite B0–B14 or add a second `DbContext`.
