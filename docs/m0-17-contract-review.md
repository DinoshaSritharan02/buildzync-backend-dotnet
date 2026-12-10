# M0-17 shared-contract review

> Historical review packet. For the 2026-11-24 implementation, current API counts/hashes, synthetic security regression evidence and unresolved D1–D13 decisions, use the [M0-17 end-to-end reference](../../buildzync-second-brain/08_team_coordination/milestones/M0-17_Shared_Contract_Freeze_End_to_End_Implementation_and_Acceptance.md). Its results do not sign this packet. Jira status and frontend parity were not reverified in the current implementation task. The relative link assumes sibling checkouts.

This packet is a proposal for Jira BZSTD-26. It is not a freeze, not a Dev2 signature, and not M0 acceptance. BZSTD-26 remains To Do. The milestone owner is Dev1 and Dev2 together. One developer cannot sign it.

Prepared against `dev-01` HEAD `40417a5701a0209304c263b538361eeaf4a0e798`. This revision opened the API files named below. It did not open frontend repositories, did not contact PostgreSQL, and did not read M1 implementation files.

## Authoritative files opened

| File | SHA-256 | Size |
|---|---|---|
| `buildzync-second-brain/02_architecture/api-contracts/v2.4/BuildZync_Final_Shared_API_Contract_v2.4_Corrected/BuildZync_API_v2.4/BuildZync_API_v2.4_Complete_Endpoint_Register.csv` | `CC45EFFA23B0A640257E832D2E89945D82FB438FB2F590B68921066B9BF84CD3` | 99,985 bytes |
| `buildzync-second-brain/02_architecture/api-contracts/v2.4/BuildZync_Final_Shared_API_Contract_v2.4_Corrected/BuildZync_API_v2.4/BuildZync_OpenAPI_3.1_Route_Security_And_Key_DTOs_v2.4.yaml` | `9858EF53EB79663B83B80CB2340C80A55C8C1C2D1F2198E3D4339F0C74DC99EC` | 783,671 bytes |

The backend-architecture copies of those two files have the same two hashes. OpenAPI `info.version` is `2.4.0`. Its description says typed schemas exist for selected flows and that `x-dto-maturity=provisional` is not a production DTO contract. The server URL is `https://api.buildzync.example` and is marked placeholder.

Also read: `00_START_HERE.md`, `SOURCE_OF_TRUTH.md`, `03_contracts/api/api_contract_index.md`, `03_contracts/database/database_contract.md`, `03_contracts/permissions/permissions_matrix.md`, `03_contracts/authentication/authentication_contract.md`, the API design guide section 4, and milestone M0-17. `docs/m0-dev1-handoff.md` lines 39–40 still say the later migrations are uncommitted and that the develop merge is pending. Proposed correction, not applied: those 16 pairs are in this HEAD, and publication to the remote remains an owner Git action.

## Count method

`Import-Csv` returned 271 data rows. `dto_maturity` is `typed_key_flow` on 10 rows and `documented_untyped_detail_review` on 261 rows. `release_state` is `core` on 264 rows, `conditional_private_link` on 4, and `conditional_ai_extension` on 3. The OpenAPI file has 10 `x-dto-maturity: typed_key_flow` markers. This count is not a review of every provisional payload.

## Priority operation parity

None of these routes is implemented as a production API in this checkout. Status `unimplemented` means no matching authorized handler was found. The Dev2 skeleton paths are not rows in the 271-row register.

| Method and path | CSV `dto_maturity` | OpenAPI | Backend | Owner | Status |
|---|---|---|---|---|---|
| `POST /v1/auth/google/attempts` | `typed_key_flow`, actor `PUBLIC` | line 21968, `security: []`, typed | Unconfigured `IGoogleOidcClient` only | Dev1, M1 delivery | DEFERRED |
| `POST /v1/auth/google/exchange` | `typed_key_flow`; session or onboarding ticket; no company verification | line 22049 | No exchange handler | Dev1 | DEFERRED |
| `POST /v1/auth/google/onboarding/complete` | `typed_key_flow`; Owner or Contractor PM from the attempt | line 22131 | No onboarding handler | Dev1 | DEFERRED |
| `GET /v1/me/linked-identities` | `typed_key_flow` | line 22220 | Not registered | Dev1 | unimplemented |
| `POST /v1/me/linked-identities/google/attempts` | `typed_key_flow`, signed-in step-up | line 22294 | Not registered | Dev1 | DEFERRED |
| `POST /v1/me/linked-identities/google/complete` | `typed_key_flow`; email does not merge accounts | line 22374 | Domain rule exists; no route | Dev1 | DEFERRED |
| `DELETE /v1/me/linked-identities/{identityId}` | `typed_key_flow` | line 22463 | Not registered | Dev1 | unimplemented |
| `POST /v1/contractor/projects/{projectId}/claims` | `typed_key_flow`, actor `CONTRACTOR_PM` | line 12031 | No live claim route | Dev2 | unimplemented |
| `GET /v1/ai/jobs/{jobId}` | `typed_key_flow` | typed marker at line 19818 | Not registered | Shared | unimplemented |
| `POST /v1/contractor/company/ai-vault/query` | `typed_key_flow`; `orgId` from server claims | typed marker at line 20370 | Not registered | Dev2 Active AI | unimplemented |
| `GET /v1/active/modules` and other `/v1/active/*` | Not a register row | Not a documented path | Anonymous 200 on `/modules`; 501 on feature routes | Dev2 | CONFLICT with “no unregistered route” |
| `GET /v1/admin/modules` and `GET /v1/admin/users` | `/modules` is not a register row. `GET /v1/admin/verification-queue` is provisional | Skeleton only | Anonymous production 200 on `/modules`; 501 on `/users` | Dev2 | CONFLICT until Dev2 classifies the skeleton |
| `GET /health` | Not in the 271-row register | Not the shared resource API | Anonymous 200 `healthy` | Dev1 | VERIFIED as a process route, not an API v2.4 operation |

OpenAPI security scheme `BearerAuth` is HTTP bearer JWT (line 22551). That names a proposed scheme. This checkout does not issue a JWT. The sampled operations also list 400, 401, 403, and 404 as `ProblemDetails`. The document does not say which of those a cross-tenant project read must return.

## Findings

| Item | Evidence | Status |
|---|---|---|
| EF ids are strings; six Dev2 behavior ids are `Guid` | `ExternalVendor` versus `ExternalVendorBehavior` | CONFLICT, no approved mapping |
| Two actor models | Domain `ActorContext` is `Guid` and `ProjectOwner`. Application identity `ActorContext` is `string` and `Owner`. CSV actors include `PUBLIC`, `AUTHENTICATED_SCOPED`, and `CONTRACTOR_PM` | CONFLICT |
| Organisation membership does not grant project access | `TenancyBoundary` constant and permissions matrix §4 | VERIFIED as a written rule and a constant. NOT_RUN as a database check |
| Money shapes disagree | OpenAPI `MoneyAmount` requires `currency` const `LKR` and `minorUnits` (lines 22863–22876). `MoneyAmountDto` uses `Currency` and `AmountMinorUnits`. `MoneyWire` has `MinorUnits` and no currency. Claim example uses scalar `totalAmountMinorUnits` | CONFLICT. Tax and rounding stay open in the design guide |
| Activation | `ProjectLifecycleBoundary` is `OPEN_POLICY`. CSV contractor signature text says signing activates a project. That text is `documented_untyped_detail_review`, not a typed schema | CONFLICT. Fail-closed tests are not an approved state machine |
| OIDC and MFA interfaces | Unconfigured adapters; Production fixture flag throws | VERIFIED as fail-closed source behavior. DEFERRED as live auth |
| Colombo Villa fixture | In-memory owner, PM, assigned and unassigned supervisor, admin. A different organisation id returns null from the fake client | VERIFIED for that fake client only. NOT_RUN on HTTP or PostgreSQL |
| Anonymous module routes | `M0SharedContractEvidenceTests` production host: `/v1/admin/modules` is 200 and `/v1/admin/users` is 501. The missing `accessToken` string is a response check, not proof about other routes | VERIFIED skeleton exposure. It is an open production security concern, not authorization |
| Cross-tenant HTTP denial | No protected project route reads stored membership | NOT_RUN |
| B13 `company_ai_doc_chunks` | Manifest `BLOCKED_PGVECTOR`; absent from the 97-table snapshot | BLOCKED, outside this packet |
| Dev3–Dev7 route parity | Those repositories were not opened | NOT_RUN |

## Role matrix

The permissions matrix is a product baseline, not an endpoint allowlist. Current HTTP routes do not enforce it.

| Actor | Written baseline | What the code does now | Status |
|---|---|---|---|
| Owner | Own project | Fake client matches owner user id | In-memory only |
| Contractor PM | Own organisation and project | Fake client also matches organisation id | In-memory only |
| Assigned supervisor | Assigned subset | Fake client uses `IsAssignedTo` | In-memory only |
| Unassigned supervisor | Deny | Fake client returns null | In-memory only |
| Platform Admin | MFA, metadata only | Unconfigured session stays closed. Fake client hides the commercial snapshot | PARTIAL |
| Suspended account | Check current account state | Domain actor has no account-status field | OPEN |
| Other tenant | Deny | No HTTP enforcement | NOT_RUN |
