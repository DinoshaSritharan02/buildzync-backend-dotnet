# FK delete default

Date: 20 November 2026
Approver: project owner
Scope: BuildZync v3.2 foreign keys whose delete action is not written in the data dictionary.

Effective rule: PostgreSQL `ON DELETE NO ACTION`, configured in EF Core as `DeleteBehavior.NoAction`.

Overrides:

- `organisation_portfolio_items.org_id` remains `ON DELETE CASCADE` because the dictionary says cascade delete with the organisation.
- `quotation_line_items.quotation_id` remains `ON DELETE CASCADE` because the dictionary says cascade delete on quotation removal.
- `company_ai_doc_chunks.doc_id` is an explicit cascade in the dictionary. It is not configured because the table is blocked by pgvector.

This decision does not approve the 98-table schema, a migration, or a database update. B0 and B1 foreign keys stay `NO ACTION`.

Review flags in `fk-decision-matrix.md` mark finance, legal, audit, approval, and project relationships whose deletion would be operationally sensitive. The approved action for those relationships is still `NO ACTION` unless the dictionary states cascade.
