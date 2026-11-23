# M0-04 T03–T06 transaction test plan

Status: review only. The SQL drafts were not executed and are not authorized.

Verdict: `M0_04_T03_T06_EXECUTION_PACKAGE_READY_FOR_OWNER_APPROVAL`.

This is a database-constraint package. A later pass would not prove API tenant isolation or HTTP authorization. `database_contract.md` line 69 places cross-organisation isolation in backend queries and policies, with optional reviewed row-level security. No `ENABLE ROW LEVEL SECURITY` or `CREATE POLICY` is present in the M0 model. No row-level security is claimed.

## Source anchors

| Fact | Evidence |
| --- | --- |
| `user_external_identities.provider_code = 'google'` | `UserExternalIdentityConfiguration.cs` lines 13–15; migration `20261119144426_AddIdentityAuthenticationFoundation.cs` line 142 |
| Unique `(issuer, subject)` | configuration lines 51–52; migration lines 198–201, index `IX_user_external_identities_issuer_subject` |
| Unique `(user_id, provider_code)` only where `link_status = 'Active'` | configuration lines 93–95; migration lines 213–218, index `IX_user_external_identities_user_id_provider_code` |
| `user_id` foreign key, no `ON DELETE` clause | migration lines 153–157, `FK_user_external_identities_users_user_id`; configuration lines 30–34 `DeleteBehavior.NoAction` |
| Null amount allowed; negative rejected | `QuotationLineItemConfiguration.cs` lines 11–13 and 26; migration `20261120055005_AddTenderQuotationsAndAgreements.cs` line 158, `ck_quotation_line_items_amount_minor_units` |
| Line item parent delete cascades | configuration line 20; migration lines 517–523, `FK_quotation_line_items_quotations_quotation_id` |
| Portfolio parent delete cascades | `OrganisationPortfolioItemConfiguration.cs` lines 23–27; migration `20261120024608_AddPortfolioItemsAndServiceCategories.cs` lines 29–34, `FK_organisation_portfolio_items_organisations_org_id` |
| Quotation and invitation organisation keys are no-action | migration `20261120055005` lines 190–193 and 235–238 omit `onDelete` |

Keys are client-supplied `varchar(64)`. These inserts do not use `nextval`, identity columns, triggers, or `migrationBuilder.Sql`. A rollback still does not reverse a sequence or an external side effect if one is later found outside this chain.

`UNIQUE(invite, file)` and `UNIQUE(PO, item_code)` are not in this package and are not claimed.

Status, kind, account, and verification columns used here have no database enum check. The token `SYNTHETIC` is a database-length-valid fixture. It is not an approved business state.

## Synthetic chain

All ids use the prefix `m0t03-`. Required parents, in insert order:

1. `users`: `id`, `full_name`, `email`, `phone`, `account_category`, `account_state`, `registered_at`.
2. `organisations`: `owner_pm_user_id` plus the required legal, registration, address, jsonb category, and verification columns. `service_categories` and `service_districts` are `'[]'::jsonb`.
3. `organisation_portfolio_items`: required title, category, year, size, and image columns.
4. `user_external_identities`: `provider_code` literal `google`, plus issuer, subject, link method, and `linked_at`. `link_status` defaults to `Active`.
5. `projects`, `tender_rounds`, `tender_invitations`, `quotations`, then `quotation_line_items`.

Unique business keys in the fixture are `m0t03-user@example.invalid`, `m0t03-reg`, `m0t03-code`, `m0t03-tender`, and `m0t03-qref`.

The organisation delete is reachable only after the no-action quotation and invitation rows that point at that organisation are removed. Those two deletes are synthetic cleanup inside the same block. They are not extra cascade claims.

## Cases

| Case | Action | Expected SQLSTATE | Savepoint |
| --- | --- | --- | --- |
| T03 | Insert the chain and read back the portfolio row, the null-amount line, and `m0t03-ext-1` | no error | outer block |
| T04 | Insert a user without `full_name` | `23502` `not_null_violation` | inner block |
| T04 | Insert a line with `amount_minor_units = -1` | `23514` `check_violation` | inner block |
| T04 | T03 line inserted with null amount | success | outer block |
| T05 | Second Active row, same issuer and subject | `23505` on `IX_user_external_identities_issuer_subject` | inner block |
| T05 | Same user and `google`, `link_status = 'Inactive'`, different issuer and subject | success | outer block |
| T05 | Second `Active` row, same user and `google`, different issuer and subject | `23505` on `IX_user_external_identities_user_id_provider_code` | inner block |
| T06 | Identity whose `user_id` is `m0t03-missing-user` | `23503` on `FK_user_external_identities_users_user_id` | inner block |
| T06 | Delete `m0t03-user` while the organisation still references it | `23503` | inner block |
| T06 | Delete `m0t03-quote` | `m0t03-line` count becomes 0 through `FK_quotation_line_items_quotations_quotation_id` | outer block |
| T06 | Delete the invitation, then `m0t03-org` | `m0t03-portfolio` count becomes 0 through `FK_organisation_portfolio_items_organisations_org_id` | outer block |

An inner block that does not raise the expected condition raises its own named exception and stops the script. The outer block then fails, so the session does not record the fixture.

## Safety envelope

- One `DO` statement. Run the whole file. Do not execute a highlighted fragment. A fragment can be invalid SQL, or, if copied out as separate inserts, can be recorded by pgAdmin as its own successful statement.
- The block checks `current_database()`, refuses every name other than `buildzync_m0_pg18_vector_sandbox`, refuses `current_user = 'postgres'`, and refuses a history count other than 16 or a last migration other than `20261121023814_AddOptionalModelLineage`.
- There is no commit statement, DDL, extension install, truncate, drop, alter, or grant.
- The final `RAISE EXCEPTION 'M0_T03_T06_FORCED_ROLLBACK'` is the expected end of a complete run. Seeing that message means the statement failed closed. Not seeing it means the whole block was not sent. Run the read-only count and stop.
- Credentials and a least-privileged role are not known. The script does not create a role. Execution stays unauthorized until the owner names that role and approves one run.

## Read-only comparison

`m0-04-t03-t06-PREPOST-READONLY.sql` counts `m0t03-%` marker rows and all other rows in the nine touched tables. Run it once before and once after any future write attempt. Marker counts must be 0 both times. If the non-marker counts differ, stop. That difference can be concurrent activity and is not automatic proof of residue. Do not retry.

## Files

| File | SHA-256 | Label |
| --- | --- | --- |
| `C:\Projects\BuildZync-Recovery\m0-migration-review\m0-04-t03-t06-SANDBOX-REVIEW-ONLY.sql` | `026CADA73EE75F78E4819481E0C1F9F4B83ABE5F887802B3ECDAB34D419A541E` | not executed, not authorized |
| `C:\Projects\BuildZync-Recovery\m0-migration-review\m0-04-t03-t06-PREPOST-READONLY.sql` | `C7C88E475EDABB9C724716CF9C8C66897584152C58B24346A28E0A03DA59BC40` | not executed, not authorized |

Do not copy either script to another database.

## Owner approval still required

This document is not consent. A later one-time execution needs a separate approval limited to T03–T06, database `buildzync_m0_pg18_vector_sandbox`, one connection, the named non-superuser role, and these two files at the hashes above. The earlier migration-replay approval does not cover test data.

## Still open outside this package

- DB-AT-01 (`database_contract.md` line 118): extension and approved seed are unmet.
- DB-AT-02 (line 119): upgrade from a previous migration on a different disposable database.
- B13 `company_ai_doc_chunks`, pgvector availability, and vector width.
- M0-17 decisions D1–D13.
- Auth and tenant policy tests.
- The two uniqueness gaps named above.
