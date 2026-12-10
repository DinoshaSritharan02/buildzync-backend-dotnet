# M1-01 OIDC attempt persistence specification

Status: PROPOSED, NOT APPROVED. No entity, EF mapping, migration, or snapshot change is authorized by this document.

```metadata
request-id: M1-01-OIDC-ATTEMPT-PERSISTENCE
status: SAMPLE
approval: NOT APPROVED
application: NOT APPLIED
proposer: Dev1
reviewer: Dev1
module: Identity
rationale: Establish restart-safe, multi-instance durable persistence for Google OIDC login attempts, anti-replay token fingerprints, and verified external identity claims for onboarding.
affected-tables: oidc_login_attempts
field-mapping: OidcLoginAttemptEntity.Id to id, StateHash to state_hash, NonceHash to nonce_hash, ExpectedAudience to audience, ClientPlatform to client_platform, RequestedCategory to requested_category, CodeChallenge to code_challenge, ExpiresAt to expires_at, ConsumedAt to consumed_at, ProofFingerprint to proof_fingerprint, VerifiedIssuer to verified_issuer, VerifiedSubject to verified_subject, VerifiedEmail to verified_email, EmailVerifiedAtProof to email_verified_at_proof, OnboardingTicketHash to onboarding_ticket_hash, TicketExpiresAt to ticket_expires_at, TicketRedeemedAt to ticket_redeemed_at, CreatedAt to created_at
api-impact: Backing persistence for POST /v1/auth/google/attempts and POST /v1/auth/google/exchange. No OpenAPI v2.4 contract change.
compatibility: Fully additive new table. Preceding migrations 20261119093531_InitialIdentityOrganisationProject through 20261121023814_AddOptionalModelLineage remain untouched.
rollout: Add OidcLoginAttemptEntity and EF mapping, register DbSet in BuildZyncDbContext, generate ordered migration 20261124120000_AddOidcLoginAttempts, register EfOidcLoginAttemptStore in DI.
rollback: Drop table oidc_login_attempts. Revert migration AddOidcLoginAttempts.
tenant-impact: Global identity table. Pre-tenant and pre-organization. Does not bypass tenant isolation or grant project access.
security-impact: Eliminates in-process memory state loss on replica scaling or restart; prevents proof and attempt replays via database-level partial unique indexes; securely binds verified Google identity to onboarding ticket.
tests: Unit, integration, concurrency race condition, cross-attempt replay, and expiry boundary tests in BuildZync.IntegrationTests.
migration-order: 17th migration in the canonical chain, ordered immediately after 20261121023814_AddOptionalModelLineage
```

## 1. Source Requirement & Architectural Context

M1-01 requires a one-time Google login attempt with independent server-side state, nonce, audience, client platform, requested category, expiry, consumption, and proof replay tracking. Shared API Contract v2.4 defines `GoogleAttemptRequest`, `GoogleAttemptReceipt`, `GoogleProofDto`, `GoogleExchangeRequest`, and `GoogleExchangeResult`. Authentication contract BZ-CONTRACT-AUTH-001 and backend architecture section 7.2 require these validations before issuing any BuildZync session.

Owner: Dev1 (Dinosha).

## 2. Why Existing Tables Cannot Be Reused

1. **`auth_challenges`:** Specified strictly for MFA OTP, password reset, and email verification. It has a single `secret_hash` column and pre-assumes an existing `user_id` context (though nullable). It lacks separate columns for state, nonce, audience, platform, category, proof fingerprint, and verified claims. Packing these into `secret_hash` collapses independent security checks and invents an unapproved purpose enum value.
2. **`auth_sessions`:** Dedicated to rotatable BuildZync refresh tokens and token family tracking. An OIDC attempt occurs pre-authentication and is not a session.
3. **`user_external_identities`:** Dedicated to established, permanent links between an existing `User` and a third-party identity. An anonymous prospect attempting Google login does not possess an account.

## 3. Proposed Schema Specification

Proposed table name: `oidc_login_attempts`. It must follow migration `20261121023814_AddOptionalModelLineage` as the 17th ordered migration and must not alter or rewrite migrations B0–B14.

| Column | Type | Nullability | Description & Governance Rule |
|---|---|---|---|
| `id` | `varchar(64)` | NOT NULL | Primary key. Opaque server attempt identifier (`att_` prefix). |
| `state_hash` | `char(64)` | NOT NULL | SHA-256 hex digest of the raw server-generated state. Raw state is never stored. |
| `nonce_hash` | `char(64)` | NOT NULL | SHA-256 hex digest of the raw server-generated nonce. Raw nonce is never stored. |
| `audience` | `varchar(255)` | NOT NULL | Expected Google OAuth 2.0 Client ID for this attempt. |
| `client_platform` | `varchar(32)` | NOT NULL | Permitted values: `'FlutterOwner'` or `'AngularContractor'`. |
| `requested_category` | `varchar(32)` | NOT NULL | Permitted values: `'OWNER'` or `'CONTRACTOR_PM'`. |
| `code_challenge` | `varchar(128)` | NULL | Reserved for future PKCE authorization-code approval. Unused until then. |
| `expires_at` | `timestamptz` | NOT NULL | Attempt deadline (default 5 minutes). Attempt cannot be consumed at or after this timestamp. |
| `consumed_at` | `timestamptz` | NULL | Timestamp of successful exchange. Set exactly once by the winning transaction. |
| `proof_fingerprint` | `char(64)` | NULL | SHA-256 hex digest of accepted proof. Globally unique across all attempts when present. |
| `verified_issuer` | `varchar(255)` | NULL | Cryptographically validated token issuer (`https://accounts.google.com`). Non-null when consumed. |
| `verified_subject` | `varchar(255)` | NULL | Cryptographically validated Google subject ID (`sub`). Non-null when consumed. |
| `verified_email` | `varchar(255)` | NULL | Validated email claim from token payload. |
| `email_verified_at_proof` | `boolean` | NOT NULL | Whether Google asserted `email_verified == true`. Defaults to `false`. |
| `onboarding_ticket_hash` | `char(64)` | NULL | SHA-256 hex digest of issued `GoogleOnboardingTicket`. Globally unique when present. |
| `ticket_expires_at` | `timestamptz` | NULL | Expiration deadline for onboarding ticket redemption (default 15 minutes). |
| `ticket_redeemed_at` | `timestamptz` | NULL | Timestamp when onboarding ticket was redeemed by M1-04. Set exactly once. |
| `created_at` | `timestamptz` | NOT NULL | Insertion timestamp (default `CURRENT_TIMESTAMP`). |

### Constraints & Invariants

```sql
ALTER TABLE oidc_login_attempts 
    ADD CONSTRAINT pk_oidc_login_attempts PRIMARY KEY (id);

ALTER TABLE oidc_login_attempts 
    ADD CONSTRAINT ck_oidc_login_attempts_platform 
    CHECK (client_platform IN ('FlutterOwner', 'AngularContractor'));

ALTER TABLE oidc_login_attempts 
    ADD CONSTRAINT ck_oidc_login_attempts_category 
    CHECK (requested_category IN ('OWNER', 'CONTRACTOR_PM'));

-- Invariant: Unconsumed attempts cannot have proof fingerprint or verified claims; consumed attempts MUST have valid proof fingerprint, verified claims, and consumed_at <= expires_at
ALTER TABLE oidc_login_attempts 
    ADD CONSTRAINT ck_oidc_login_attempts_consumed_state 
    CHECK (
        (consumed_at IS NULL AND proof_fingerprint IS NULL AND verified_issuer IS NULL AND verified_subject IS NULL) OR 
        (consumed_at IS NOT NULL AND proof_fingerprint IS NOT NULL AND verified_issuer IS NOT NULL AND verified_subject IS NOT NULL AND consumed_at <= expires_at)
    );

-- Invariant: Onboarding tickets require a consumed attempt; ticket expiry and redemption must respect lifecycle boundaries
ALTER TABLE oidc_login_attempts 
    ADD CONSTRAINT ck_oidc_login_attempts_ticket_state 
    CHECK (
        (onboarding_ticket_hash IS NULL AND ticket_expires_at IS NULL AND ticket_redeemed_at IS NULL) OR 
        (
            consumed_at IS NOT NULL AND 
            onboarding_ticket_hash IS NOT NULL AND 
            ticket_expires_at IS NOT NULL AND 
            ticket_expires_at >= consumed_at AND 
            (ticket_redeemed_at IS NULL OR (ticket_redeemed_at >= consumed_at AND ticket_redeemed_at <= ticket_expires_at))
        )
    );
```

### Index Specifications

```sql
-- Partial unique index: Precludes the same token proof from being accepted across multiple attempts
CREATE UNIQUE INDEX ix_oidc_login_attempts_proof_fingerprint 
    ON oidc_login_attempts (proof_fingerprint) 
    WHERE proof_fingerprint IS NOT NULL;

-- Partial unique index: Precludes duplicate ticket issuance or collision
CREATE UNIQUE INDEX ix_oidc_login_attempts_onboarding_ticket_hash 
    ON oidc_login_attempts (onboarding_ticket_hash) 
    WHERE onboarding_ticket_hash IS NOT NULL;

-- Index for background cleanup/purge jobs targeting expired attempts
CREATE INDEX ix_oidc_login_attempts_expires_at 
    ON oidc_login_attempts (expires_at);

-- Index for background cleanup of expired unredeemed onboarding tickets
CREATE INDEX ix_oidc_login_attempts_ticket_expires_at 
    ON oidc_login_attempts (ticket_expires_at) 
    WHERE ticket_expires_at IS NOT NULL;
```

## 4. Verified Identity Persistence & Onboarding Reconstruction

### 4.1 Tamper-Proof Claim Extraction
Client requests cannot supply `issuer`, `subject`, `role`, or `organisation`.
During `POST /v1/auth/google/exchange`:
1. The backend cryptographically validates the incoming Google ID Token using trusted RS256 public keys.
2. `verified_issuer`, `verified_subject`, `verified_email`, and `email_verified_at_proof` are extracted directly from the validated claims principal.
3. If no existing account matches `(verified_issuer, verified_subject)` in `user_external_identities`:
   - A random onboarding ticket is generated (`obt_` + 256 bits entropy).
   - Its SHA-256 hash is computed.
   - The attempt is updated atomically with both the proof fingerprint, the verified identity claims, the ticket hash, and `ticket_expires_at`.

### 4.2 M1-04 Onboarding Identity Reconstruction
When the client calls M1-04 onboarding endpoints (`POST /v1/onboarding/owner` or `POST /v1/onboarding/contractor`):
1. The client presents the raw `ticketId`.
2. The server hashes `ticketId` with SHA-256.
3. The server queries `oidc_login_attempts` matching `onboarding_ticket_hash = @hash`.
4. The verified identity (`verified_issuer`, `verified_subject`, `verified_email`, `email_verified_at_proof`) and `requested_category` are retrieved directly from the database row.
5. `OnboardingService.Link` creates `UserExternalIdentity` using these server-verified values, guaranteeing that client manipulation cannot alter identity linkage.

## 5. Onboarding Ticket Security & Atomic Transactional Redemption

The onboarding ticket is a separate, single-use credential with distinct lifecycle rules:
1. **Independent Expiry:** `ticket_expires_at` defaults to 15 minutes, independent of the shorter 5-minute login attempt deadline (`expires_at`).
2. **Atomic One-Time Redemption with Claim Retrieval:**
   Redemption in M1-04 must execute inside the same ACID database transaction that creates the new user account:
   ```sql
   UPDATE oidc_login_attempts
   SET ticket_redeemed_at = @now
   WHERE onboarding_ticket_hash = @ticketHash
     AND ticket_redeemed_at IS NULL
     AND ticket_expires_at > @now
   RETURNING id, verified_issuer, verified_subject, verified_email, email_verified_at_proof, requested_category;
   ```
   - If zero rows are returned, the transaction rolls back immediately; the ticket is invalid, expired, or already redeemed (`OnboardingRejection.ExpiredTicket` or `OnboardingRejection.ReplayedTicket`).
   - If a row is returned, the application creates `User`, `Organisation` (for contractor), `OrganisationMembership`, and `UserExternalIdentity` within that exact same database transaction.
   - If any step fails during onboarding entity persistence, the transaction rolls back completely—restoring the unredeemed state (`ticket_redeemed_at` remains NULL) so the user can correct errors before ticket expiration.
   - Once committed, `ticket_redeemed_at` is permanently set, preventing any concurrent redemption or replay.
3. The onboarding ticket is not a session, does not issue JWT access tokens, and does not grant organization verification or project access.

## 6. Proof Replay Protection & Concurrency Controls

1. **Attempt Consumption:**
   During `POST /v1/auth/google/exchange`, consumption and claim association are executed in a single atomic SQL operation:
   ```sql
   UPDATE oidc_login_attempts
   SET consumed_at = @now,
       proof_fingerprint = @fingerprint,
       verified_issuer = @issuer,
       verified_subject = @subject,
       verified_email = @email,
       email_verified_at_proof = @emailVerified,
       onboarding_ticket_hash = @ticketHash,
       ticket_expires_at = @ticketExpiresAt
   WHERE id = @attemptId
     AND consumed_at IS NULL
     AND expires_at > @now;
   ```
2. **Concurrency Invariant:**
   If two concurrent HTTP requests present the same `attemptId`, exactly one request succeeds (`RowsAffected == 1`). The competing request receives `RowsAffected == 0` and is immediately rejected with `GoogleBindingRejection.Replay`.
3. **Cross-Attempt Proof Replay Invariant:**
   If an attacker submits the identical Google ID token to a second distinct attempt, the database partial unique index `ix_oidc_login_attempts_proof_fingerprint` raises a unique constraint violation (`23505`). The transaction safely rolls back, preventing token reuse across attempts.

## 7. Migration Governance Strategy (M0 vs M1)

### 7.1 Preservation of M0 Baseline Evidence
The M0 baseline is officially closed and immutable:
- 16 ordered migrations (from `20261119093531_InitialIdentityOrganisationProject` to `20261121023814_AddOptionalModelLineage`).
- 97 canonical mapped application tables.
- One canonical `BuildZyncDbContext`.

Historical M0 acceptance tests (`tests/BuildZync.IntegrationTests/M0SchemaGovernanceTests.cs`) test the M0 state specifically. They must not be rewritten or degraded.

### 7.2 M1 Model Inventory Delta
1. **Table Count Delta:**
   Adding `oidc_login_attempts` brings the canonical mapped table count from **97** to **98**.
2. **Distinction from Database v3.2 ER Inventory:**
   Database v3.2 inventory originally listed 98 tables including `company_ai_doc_chunks`. In M0, `company_ai_doc_chunks` was deliberately excluded from B13 pending pgvector infrastructure approval. Under M1, `company_ai_doc_chunks` remains strictly excluded. The 98th table in M1 is `oidc_login_attempts`, NOT `company_ai_doc_chunks`.
3. **Governance Test Architecture:**
   M1 governance checks are added in a dedicated test suite (or parameterized by milestone) validating:
   - Canonical migration count == 17.
   - 17th migration == `20261124120000_AddOidcLoginAttempts`.
   - Canonical table count == 98.
   - `company_ai_doc_chunks` remains unmapped.

## 8. Retention and Purge Policy

1. **Active Attempt TTL:** 5 minutes.
2. **Onboarding Ticket TTL:** 15 minutes.
3. **Cleanup Policy:**
   Periodic background worker executes:
   ```sql
   DELETE FROM oidc_login_attempts
   WHERE expires_at < @cutoffDate
     AND (ticket_expires_at IS NULL OR ticket_expires_at < @cutoffDate);
   ```
   A retention grace period of 7 days for consumed records is recommended for audit traceability before hard deletion.

## 9. Non-Functional Guarantees

- No monetary columns.
- No project-access grants.
- No client-controlled role or tenant assignment.
- No foreign key to `users` on `oidc_login_attempts` (pre-account entity; prevents orphan constraints).
- Authorization-code and PKCE remain disabled (`code_challenge` remains NULL).

## 10. Next Steps After Approval

Upon receiving formal approval (`APPROVE EXT-M1-01-01 AMENDED`):
1. Create `src/BuildZync.Domain/Modules/Identity/OidcLoginAttemptEntity.cs`.
2. Create `src/BuildZync.Infrastructure/Persistence/Configurations/OidcLoginAttemptConfiguration.cs`.
3. Add `public DbSet<OidcLoginAttemptEntity> OidcLoginAttempts => Set<OidcLoginAttemptEntity>();` to `BuildZyncDbContext.cs`.
4. Generate EF migration: `20261124120000_AddOidcLoginAttempts.cs`.
5. Implement `EfOidcLoginAttemptStore.cs` replacing `MemoryOidcLoginAttemptStore.cs` in DI.
6. Verify against disposable M1 integration database without touching `buildzync_dev` or `buildzync_m0_fresh_test`.
