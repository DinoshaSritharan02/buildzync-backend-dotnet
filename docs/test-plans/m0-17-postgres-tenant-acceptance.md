# M0-17 tenant acceptance tests that were not run

These cases were not executed. PostgreSQL was not contacted. No session token was issued. The in-memory Colombo Villa client is not a substitute.

The OpenAPI file documents `ProblemDetails` responses with status descriptions 400, 401, 403, and 404 on sampled operations. It does not say which status a cross-tenant project read must use. Do not treat 401, 403, or 404 as the expected result until D9 in `docs/m0-17-approval-matrix.md` is signed. Record the status that actually occurs and mark it undecided if the signed contract still does not choose one.

## Preconditions

- D1 and D2 are signed, so the test uses one actor model and one role-name table.
- D4 is signed, so anonymous `/v1/active/modules` and `/v1/admin/modules` have an explicit production disposition.
- A protected project route exists and loads organisation membership and project membership on the server.
- The database is a new disposable database approved by the owner for that run. Do not use `buildzync_dev` or `buildzync_migration_test`.
- Apply the reviewed migration chain only to that disposable database. Record the last migration id.
- The session comes from the approved issuer. A client-supplied role or organisation id is not authority.

## Cases

1. Owner of project A requests project B. Expected access: deny. Status code: undecided until D9. Capture the problem `errorCode` if present.
2. Contractor PM of organisation A requests a project stored for organisation B, including when the body names organisation B. Expected access: deny. Status code: undecided until D9.
3. Assigned supervisor requests an assigned project subset and then an unassigned project. Expected access: allow only the assigned subset. The unassigned response must not be an empty 200 that can be mistaken for authorization. Status code: undecided until D9.
4. Platform Admin without server-side MFA requests governance data. Expected access: deny. Platform Admin with MFA requests private commercial fields. Expected access: deny until an allowlist is approved. Status codes: undecided until D9.
5. A suspended account presents a previously valid session. Expected access: deny, using the signed suspension rule only. Do not invent the rule in the test.
6. Anonymous `GET /v1/active/modules` and `GET /v1/admin/modules` are observed and compared with the D4 decision. HTTP 200 is not evidence that tenant enforcement passed.
7. The same approved create request is replayed. Expected result: no second project and no second ledger row. Do not run this case while activation and money policy remain unsigned.

## Evidence to keep

Database name, migration id, request id, actor id source, HTTP status, `Content-Type`, problem `status`, problem `errorCode`, and whether a row was inserted. Store that record outside this file after the run. Until then every case stays `NOT_RUN`.
