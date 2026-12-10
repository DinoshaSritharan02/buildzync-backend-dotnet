# Dev2 schema handoff

Dev1 mapped the physical tables. Dev2 still owns the Active-to-Handover behavior and the Admin governance APIs. This mapping does not implement those features.

Dev2 should review, and not duplicate, the entities under:

- `BuildZync.Domain/Modules/Execution`
- `BuildZync.Domain/Modules/Workforce`
- `BuildZync.Domain/Modules/Procurement`
- `BuildZync.Domain/Modules/Commercial`
- `BuildZync.Domain/Modules/Administration`

Persistence rules already applied:

- Undocumented foreign keys use `ON DELETE NO ACTION`.
- `quotation_line_items.quotation_id` and `organisation_portfolio_items.org_id` stay `CASCADE` because the dictionary says so.
- Money columns stay integer minor units or the exact `NUMERIC` scale in the dictionary. No tax or rounding rule was added.
- `row_version` is a concurrency token with default 1. PostgreSQL does not increment it.
- Status values remain strings. No project becomes active from an invitation, quotation, or one-sided agreement.
- `company_ai_doc_chunks` is not mapped. Do not replace `vector(1536)`.

Submit changes through `docs/database/schema-change-submission.md`. Do not add a second `DbContext` or a second migration chain.
