# M0-17 approval requests

This file asks for decisions. It does not record them. No stakeholder has signed it. `APPROVED_WITH_EVIDENCE` is not used because no written approval was found. Every row is `OPEN` and `REVIEW_REQUESTED`.

## 2026-11-24 evidence reconciliation — no approvals added

The historical baseline and evidence cells below remain the original decision requests. Current backend baseline is `DEV01-M0-M1` at `532fa0757fb5ba9f3b282293b376700ad38f5653`: 17 migrations and 98 snapshot tables, including the M1 OIDC addition. These counts are model evidence, not a live schema inspection. M0-02 PostgreSQL 19 / pgvector 0.8.7 environment evidence is recorded in `docs/database/postgresql-environment.md`; D13's historical extension-installation blocker is resolved, while B13 embedding/model/dimension/schema decisions remain open and no chunk-table migration is added.

The uncommitted M0-17 changes strengthen the existing synthetic client with current synthetic account, membership, project-grant and participant checks and withhold Supervisor contract amounts. They do not choose D1/D2 role or ID mappings, resolve D4 production route policy, or establish live HTTP/database tenant security. Selected C#/JSON design-candidate checks do not freeze the 10 typed OpenAPI operations. All D1–D13 states and sign-off lines remain unchanged.

The complete implementation, test evidence, gap register and Dev1–Dev2 handoff are in the sibling Second Brain document [M0-17 end-to-end reference](../../buildzync-second-brain/08_team_coordination/milestones/M0-17_Shared_Contract_Freeze_End_to_End_Implementation_and_Acceptance.md). This relative link assumes sibling repository checkouts.

Dev1 evidence already on `dev-01`, and not formally accepted, is one `BuildZyncDbContext`, 16 migration pairs, 97 snapshot tables, fail-closed auth interfaces, and a production fixture-flag refusal. Those facts do not answer the rows below.

| ID | Decision | Evidence | Options, with no choice made here | Decision maker | Affects | Blocks M0-17 freeze? | State |
|---|---|---|---|---|---|---|---|
| D1 | Which actor object is canonical? | Domain `ActorContext`: `Guid`, `ProjectOwner`. Application `ActorContext`: `string`, `Owner` | Keep the domain actor for Active handlers, keep the application actor for session boundaries, or define a third mapping. A silent cast is not proposed | Dev1 and Dev2 | M0 handlers, M1 session, Dev4/Dev6 | Yes | OPEN |
| D2 | How do role names translate? | CSV actors include `PUBLIC`, `AUTHENTICATED_SCOPED`, `CONTRACTOR_PM`. Google attempt requests `OWNER` or `CONTRACTOR_PM`. Domain enum uses `ProjectOwner` | Publish one translation table before clients bind to either enum | Dev1 and Dev2 | All clients | Yes | OPEN |
| D3 | How do six `*Behavior` `Guid` ids relate to EF string ids? | `ExternalVendorBehavior.Id` is `Guid`. `ExternalVendor.Id` is `string`. Sample proposal is `NOT APPROVED` | Approve a mapping, or keep behavior objects non-persistent | Dev2 proposes; Dev1 approves any migration | Procurement persistence | No for the written freeze if the behavior objects stay non-persistent. Yes before any migration | OPEN |
| D4 | What is the production policy for anonymous Dev2 skeletons? | `GET /v1/active/modules` and `GET /v1/admin/modules` return HTTP 200 with no `RequireAuthorization`. Other mapped skeleton routes return 501. Neither `/modules` path is in the 271-row register | Remove them from Production, require a future session, or label them as explicit public metadata. Current 200 is an outstanding security concern, not implemented authorization | Dev2, with owner acceptance of the exposure | Active and Admin hosts | Yes | OPEN |
| D5 | Which API v2.4 surface is in the M0-17 freeze? | CSV: 10 `typed_key_flow`, 261 `documented_untyped_detail_review`. OpenAPI repeats those 10 typed markers. 264 rows are `core` | Freeze only the 10 typed operations as design references, or wait for more typing. Provisional rows are not frozen JSON | Owner, with Dev1 and Dev2 for their modules | M0 contract, M1, clients | Yes | OPEN |
| D6 | Which money JSON is canonical? | OpenAPI `MoneyAmount` requires `currency` const `LKR` and `minorUnits`. `MoneyAmountDto` uses `Currency` and `AmountMinorUnits`. `MoneyWire` has `MinorUnits` only. Design guide section 4 leaves tax and rounding open | Choose one shape later. This packet does not add currency to `MoneyWire` or remove it from the fixture | Owner | Finance, Dev2 fixture, Dev4/Dev6 | Yes before a money-contract freeze. The conflict must stay visible either way | OPEN |
| D7 | Does two-party signature activate a project? | `ProjectLifecycleBoundary` is `OPEN_POLICY` and current causes are denied. Untyped CSV text for contractor agreement sign says signing activates the project | Keep activation denied until a written state machine exists. Do not treat the fail-closed tests as that machine | Owner, then Dev1 | M0-05, agreements | Yes before activation is included in the freeze | OPEN |
| D8 | Who owns the Colombo Villa ACTIVE fixture? | `ActiveProjectSyntheticFixture`, ids in `SyntheticFixtureIds`, production flag in `SyntheticFixtureEnvironment` | Dev2 owns the fixture graph. Dev1 owns the production refusal. It is not a live ACTIVE project | Dev2, acknowledged by Dev1 | Dev4 and Dev6 mocks | Yes | OPEN |
| D9 | Where must tenant denial be proven? | In-memory fake client returns null for a different organisation id. No protected HTTP route reads stored membership. The seven database cases are `NOT_RUN` | Accept in-memory evidence only as fixture evidence, and require a later disposable-database run for live denial | Dev1 session boundary; Dev2 protected reads | M0-17 test harness | Yes before claiming cross-tenant denial | OPEN |
| D10 | Where is the session boundary? | Typed Google exchange can return `Authenticated`, `OnboardingRequired`, or `AccountLinkRequired`. Unconfigured callback returns no token | Keep onboarding and session issuance in M1. Do not treat an onboarding ticket as a session | Dev1 | M1 | No for documenting the gap. Yes before live login is accepted | OPEN |
| D11 | Who runs which tests? | Dev1 owns schema, identity, and migration tests. Dev2 owns Active and Admin handler tests. Milestone M0-17 names both | Record that split in the freeze text. A green Dev1 suite does not cover Dev2 authorization | Dev1 and Dev2 | CI ownership | Yes | OPEN |
| D12 | Are Dev3–Dev7 clients aligned? | No frontend repository was opened | Each client owner checks the typed operations they consume. No parity is claimed | Dev3, Dev4, Dev5, Dev6, Dev7 | Three client apps | Yes before a cross-client parity claim. No for a backend-only gap list | OPEN |
| D13 | Is B13 in this packet? | `company_ai_doc_chunks` is `BLOCKED_PGVECTOR` and is outside the 97 mapped tables | Leave it out of the M0-17 signature | Owner, then Dev1 | Database | No. It remains a separate blocker | OPEN |

## Sign-off lines

Leave these blank until a person signs. A test run is not a signature.

- D1–D2 actor and role names: Dev1 date, Dev2 date, decision, evidence link.
- D4 anonymous skeleton exposure: Dev2 date, owner date, decision, evidence link.
- D5, D6, D7 contract scope: owner date, decision, evidence link.
- D8–D11 fixture and test split: Dev1 date, Dev2 date, decision, evidence link.
- M0-17 freeze: owner date. Not available from this document.
