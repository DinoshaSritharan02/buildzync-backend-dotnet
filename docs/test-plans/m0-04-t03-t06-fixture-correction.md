# M0-04 T03–T06 fixture correction

Status: preparation record. This agent did not execute v2. The owner later reported one manual run; that result is recorded in the M0-04 acceptance review. The original v1 authorization was already consumed and was not reused.

Verdict when this file was written: `M0_04_T03_T06_V2_FIXTURE_PACKAGE_READY_FOR_OWNER_REVIEW`.

Later owner evidence is recorded in `docs/test-plans/m0-04-sandbox-database-acceptance-review.md` as `M0_04_T03_T06_EVIDENCE_RECORDED`. The owner reported `M0_T03_PASS`, `M0_T04_PASS`, `M0_T05_PASS`, `M0_T06_PASS`, and `M0_T03_T06_FORCED_ROLLBACK` (`P0001`), with zero marker rows and zero other rows before and after. This agent did not execute the SQL. DB-AT-01, DB-AT-02, B13, pgvector, and M0-17 stay open.

## Observed failure

The approved run of `m0-04-t03-t06-SANDBOX-REVIEW-ONLY.sql` stopped while inserting `tender_rounds`:

`null value in column "created_at" of relation "tender_rounds" violates not-null constraint` (`23502`).

The insert listed `id`, `project_id`, `owner_user_id`, `kind`, and `status`, and omitted `created_at`. `M0_T03_T06_FORCED_ROLLBACK` was not reached. The unchanged pre/post script then showed `marker_rows=0` and `other_rows=0` on all nine tables. That count shows no marker residue. It does not show that T03–T06 passed.

## Root cause

`tender_rounds.created_at` is `timestamptz NOT NULL` and has no default.

- Migration `20261120055005_AddTenderQuotationsAndAgreements.cs` line 26: `created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)` with no `defaultValue`.
- Snapshot lines 7022–7024: `DateTimeOffset` `CreatedAt`, no `HasDefaultValue`. A non-nullable value type is required even though the property block does not call `IsRequired()`.
- Configuration `TenderRoundConfiguration.cs` line 27 maps `created_at` and does not call `IsRequired()` or `HasDefaultValue`. The earlier fixture treated that omission as optional. The migration and the live `23502` show the column is required.

No later migration alters this column. Source migrations contain no `AddColumn`, `migrationBuilder.Sql`, or `CREATE TRIGGER` for this chain.

## Columns the first fixture omitted

These are the same class of gap. v1 would have hit the next one after `created_at` was filled.

| Table | Column | Required, no default | v1 |
| --- | --- | --- | --- |
| `tender_rounds` | `created_at` | migration line 26; snapshot 7022–7024 | omitted; this was the observed `23502` |
| `tender_invitations` | `submission_deadline` | migration line 222; snapshot `DateOnly` | omitted |
| `tender_invitations` | `created_at`, `updated_at` | migration lines 225–226 | omitted |
| `quotations` | `total_bid_minor_units` | migration line 171; snapshot `long` | omitted |
| `quotations` | `proposed_duration_months` | migration line 172; snapshot `int` | omitted |
| `quotations` | `created_at`, `updated_at` | migration lines 177–178 | omitted |
| `quotations` | `proposed_start_date`, `estimated_completion_date` | migration lines 181–182; snapshot `DateOnly` | omitted |
| `quotation_line_items` | `quantity` | migration line 149 `numeric(12,2)` `nullable: false`; snapshot 6775–6778 | omitted |

`amount_minor_units` stays nullable. The check is `amount_minor_units IS NULL OR amount_minor_units >= 0` (migration line 158). Null remains the allowed T04 case. Negative remains the `23514` case. v2 supplies `quantity = 1.00` on both line inserts so a missing quantity cannot be mistaken for the amount check.

`users`, `organisations`, `projects`, `organisation_portfolio_items`, and `user_external_identities` already received every required no-default column in v1. v2 keeps those values and adds a second user and organisation used only for the named no-action delete.

`SYNTHETIC` is within the mapped varchar lengths. No database enum check exists for status, kind, account, or verification columns. The token is not an approved business state.

## v2 behavior

File: `C:\Projects\BuildZync-Recovery\m0-migration-review\m0-04-t03-t06-SANDBOX-REVIEW-ONLY-v2.sql`

SHA-256: `28AC5972C6C831925099170466C399E50F71A041FA3C439D960D250FAF77B7F2`

The original SQL hash is still `026CADA73EE75F78E4819481E0C1F9F4B83ABE5F887802B3ECDAB34D419A541E`. The pre/post hash is still `C7C88E475EDABB9C724716CF9C8C66897584152C58B24346A28E0A03DA59BC40`.

One `DO` block. It refuses every database other than `buildzync_m0_pg18_vector_sandbox`, refuses unless both `current_user` and `session_user` are `buildzync_app`, refuses a history count other than 16 or a last migration other than `20261121023814_AddOptionalModelLineage`, and refuses when any `m0t03-` marker is already present. Required timestamps without defaults use `CURRENT_TIMESTAMP`. Required dates use `DATE` literals. There is no commit statement, DDL, extension, truncate, drop, alter, or grant.

Setup inserts sit outside the negative-test handlers. An unexpected `23502` from setup aborts the block and cannot satisfy a negative test. Each negative handler accepts only the expected SQLSTATE plus the expected column or constraint name. Any other name is re-raised. The four notices are:

1. `M0_T03_PASS` after the chain and the read-back assertions.
2. `M0_T04_PASS` after `users.full_name` returns `23502`, `ck_quotation_line_items_amount_minor_units` returns `23514`, and the null amount row is still present.
3. `M0_T05_PASS` after the inactive row inserts, `IX_user_external_identities_issuer_subject` returns `23505`, and `IX_user_external_identities_user_id_provider_code` returns `23505`.
4. `M0_T06_PASS` after `FK_user_external_identities_users_user_id` returns `23503`, `FK_organisations_users_owner_pm_user_id` returns `23503` on delete of `m0t03-user-ref`, the quotation delete removes `m0t03-line`, and the organisation delete removes `m0t03-portfolio`.

`M0_T03_T06_FORCED_ROLLBACK` is the statement after `M0_T06_PASS`. A complete expected run shows all four notices and that marker. An earlier exception, including another `23502`, is a fixture failure even if an earlier notice was printed. Rollback of the marker rows does not prove the cases passed.

The invitation delete remains only so the no-action organisation keys do not block the portfolio cascade. It is not a third cascade claim.

## Static checks

No database command was run. Python and a SQL parser were not available, so the scan was textual:

- one `DO`
- four `M0_T0x_PASS` notices, in order, before the forced exception
- zero commit, drop, truncate, alter, grant, create, extension, psql meta-command, password, or other database name
- 17 `INSERT`, 4 `DELETE`, all limited to `m0t03-` ids
- original hashes unchanged
- protected M0 hashes unchanged, 8 of 8
- 16 migration sources, 16 designers, 97 `b.ToTable` entries
- M0 `dev-01` at `40417a5701a0209304c263b538361eeaf4a0e798`
- M1 `feature/dev1-m1` at `6cc07e17c019a633abf47a51690382d91d0b8233`

## Limits

Source migrations show no trigger and no sequence default on these nine tables. A trigger or sequence created outside the migrations was not inspected, because this task forbids a database connection. `CURRENT_TIMESTAMP` is not a sequence. A rollback still would not undo an external side effect.

If PostgreSQL reports a not-null column or a unique/foreign-key name different from the source name, v2 aborts instead of printing that case as passed. That fail-closed path is not a schema change.

## Approval still required

This file is not consent. A future run needs a new authorization, separate from the consumed v1 approval, limited to one execution of `m0-04-t03-t06-SANDBOX-REVIEW-ONLY-v2.sql` at SHA-256 `28AC5972C6C831925099170466C399E50F71A041FA3C439D960D250FAF77B7F2`, on `buildzync_m0_pg18_vector_sandbox`, as `buildzync_app`, with the unchanged pre/post script run before and after. Pass evidence is all four PASS notices, the forced-rollback marker, and nine-table counts identical to the pre-run.
