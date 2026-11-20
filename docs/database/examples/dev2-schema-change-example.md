# Example Dev2 schema proposal

This file is a synthetic submission example. It is not a request to create a table, and it is not approval to generate a migration.

## Proposal

- Source requirement: Active Project work-package tracking from the Active-to-Handover workflow. The exact table is not approved in this example.
- Feature owner: Dev2.
- Physical schema owner: Dev1.
- Proposed entity: none in this example. Replace this line with one entity name when a real proposal is ready.
- Table and columns: list the v3.2 table id, column names, nullability, and PostgreSQL types. Do not add fields that are not in the dictionary.
- Foreign keys and delete behavior: name each foreign key. Delete behavior stays `NoAction` unless an approved decision says otherwise.
- Indexes and uniqueness: list proposed unique keys and state whether any uniqueness is partial.
- Tenant and project access: say which organisation and project columns scope the rows. Dev2 feature code must not treat a route id as proof of access.
- Money and concurrency: say whether any column is a minor-unit amount or a `row_version`. Do not populate live amounts while rounding policy is open.
- DbContext impact: Dev2 may supply an entity and configuration proposal. Dev1 adds it to the single `BuildZyncDbContext` configuration assembly. Dev2 does not add a DbContext, a migration, or a snapshot.
- Compatibility impact: say whether the change is additive. Do not edit `20261119093531_InitialIdentityOrganisationProject` or `20261119144426_AddIdentityAuthenticationFoundation`.
- Test evidence: name the domain tests Dev2 will run before review, and the disposable database Dev1 will use after approval.
- Open assumptions: record every `OPEN_POLICY` or `FEATURE_GATED` item. Those items stay out of the migration.
- Dependency order: name the existing migration that the new migration must follow.
- Dev1 review: Dev1 accepts or returns the proposal. Only Dev1 generates and orders the migration.

## Boundary

Dev2 owns Active Project through Handover feature behavior and Admin governance APIs. Dev1 owns the physical schema and canonical migrations. Dev2 can build feature modules against the published contracts and fixtures while a proposal is under review. Approved schema changes are integrated by Dev1 and require tests before Dev2 depends on them.
