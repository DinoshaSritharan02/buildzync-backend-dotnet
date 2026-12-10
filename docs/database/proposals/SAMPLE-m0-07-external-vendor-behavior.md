# SAMPLE schema proposal — procurement behavior identifiers

This file is a representative Dev2-to-Dev1 submission template. It is `SAMPLE`, `NOT APPROVED`, and `NOT APPLIED`. It does not authorize `dotnet ef migrations add`, a snapshot edit, or a database update.

```metadata
request-id: SAMPLE-M0-07-EXTERNAL-VENDOR-BEHAVIOR
status: SAMPLE
approval: NOT APPROVED
application: NOT APPLIED
proposer: Dev2
reviewer: Dev1
module: Procurement
rationale: Show the unresolved Guid behavior identifiers beside the canonical string identifiers. Do not convert either side.
affected-tables: external_vendors; external_purchase_orders; no column change requested
field-mapping: ExternalVendorBehavior.Id is Guid and ExternalVendor.Id is string; ExternalVendorBehavior.OrganisationId has no ExternalVendor.OrganisationId property; ExternalPurchaseOrderBehavior.Id is Guid and ExternalPurchaseOrder.Id is string
api-impact: No Shared API v2.4 DTO change is proposed. MoneyAmount currency remains unresolved and is outside this sample.
compatibility: No forward or backward schema change. Existing string ids stay in place.
rollout: None. Dev1 does not generate a migration from this file.
rollback: None. No migration is ordered or applied.
tenant-impact: Organisation membership still does not grant project access. This sample does not change tenant filtering.
security-impact: This sample does not grant authentication, authorization, or an anonymous production route.
tests: Compare the existing Guid and string property types. Do not add a persistence mapping.
migration-order: none — the current ordered chain remains the sixteen checked-in pairs ending at 20261121023814_AddOptionalModelLineage
```

## Database-contract fields

These are the minimum fields from `database_contract.md`. Every value is unresolved or not proposed. None of them authorizes a migration.

- module/owner: Procurement. Proposer Dev2. Ordered-migration owner Dev1.
- reason/URS IDs: illustrate the identifier difference. No URS id is cited.
- table names and columns: `external_vendors.id` and `external_purchase_orders.id` remain `string`. No column is added or renamed.
- tenant/role scoping: unchanged. No role is granted.
- FK/delete rule: none proposed.
- indexes and uniqueness: none proposed. `UNIQUE(PO,item_code)` stays unresolved.
- data backfill: none.
- old→new JSON DTO: none.
- money/status impact: none. Currency and activation stay outside this sample.
- required migration version: none.
- rollback limitations: none, because no migration is ordered.
- tests: existing Guid-versus-string type comparison only.
- affected clients and reviewers: no client change. Reviewer Dev1. Approval is not given.

## Review checklist

- [ ] Dev2 confirms the affected tables and identifier difference.
- [ ] Dev1 confirms no snapshot or migration edit.
- [ ] API, tenant, and security impact remain unresolved until a separate approval.
- [ ] PostgreSQL migration and rollback tests are scheduled only after approval.

`company_ai_doc_chunks` and pgvector are not part of this sample. M0-17 is not frozen by this file.
