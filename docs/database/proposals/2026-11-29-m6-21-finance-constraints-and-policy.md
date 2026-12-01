# Schema & Policy Proposal — Financial Uniqueness Constraints, Tax & Rounding (`M6-21` / `BZSTD-104`)

```metadata
request-id: PROP-M6-21-FINANCE-CONSTRAINTS-20261129
status: APPLIED
approval: APPROVED (DEC-M6-21-POLICY-2026-11-30)
application: APPLIED (Migration 20261130083011_AddM5MediaUploadIntentsM6FinanceAndUniqueConstraints)
proposer: Dev1 (in coordination with Dev2 Commercial/Finance)
reviewer: Dev1
module: Procurement / Finance
rationale: Resolve open uniqueness constraints flagged in M0-03/M6-21 (purchase_order_lines, external_payment_records, payment_allocations) and lock formal PO decisions for tax, rounding, and retention.
affected-tables: purchase_order_lines, external_payment_records, payment_allocations, milestone_claims
field-mapping: Add UNIQUE(purchase_order_id, item_code) WHERE item_code IS NOT NULL on purchase_order_lines; UNIQUE(claim_id, payment_ref) on external_payment_records; UNIQUE(payment_event_id, claim_id) on payment_allocations; CHECK(total_claimed_minor_units >= 0) on milestone_claims; CHECK(amount_paid_minor_units > 0) on external_payment_records
api-impact: Aligns DB uniqueness with PaymentProofService duplicate-ref checks and FinanceReconciliationCalculator allocation invariants
compatibility: Safe additive unique indexes once test/dev rows are verified free of duplicate payment_ref per claim
rollout: PO signs tax/rounding/retention + D6 canonical money wire -> Dev1 generates ordered migration -> enable EfClaimWorkspace/EfPaymentProofWorkspace persistence
rollback: Drop added unique indexes/CHECK constraints in Down(); non-destructive to rows
tenant-impact: Scopes payment_ref uniqueness to claim_id (avoiding false cross-tenant collisions on generic bank slip references)
security-impact: Prevents duplicate bank slip replay & over-allocation of verified payments across claims
tests: M6MoneyIntegrityTests + FinanceReconciliationCalculator tests verify integer overflow, fail-closed tax/rounding, currency lock, and balance checks offline
migration-order: Ordered after migration 19; no dependency on B13
```

## Unresolved Financial Decisions (`OPEN_POLICY`)
1. **D6 Canonical Money JSON**: Reconcile `MoneyAmount` (`{ currency: "LKR", minorUnits }`), `MoneyAmountDto` (`Currency`, `AmountMinorUnits`), and `MoneyWire` (`MinorUnits` string).
2. **Tax Policy (`LkrMinorUnits.TaxPolicyApproved = false`)**: Define VAT/NBT/SSCL rate configurability, line-vs-invoice tax calculation point, and tax-inclusive vs exclusive agreement sum semantics.
3. **Rounding Policy (`LkrMinorUnits.RoundingPolicyApproved = false`)**: Define rounding rule (`HalfUp` vs `BankersRounding`) for fractional `quantity * unit_rate_minor_units` and tax calculations. Until approved, `LkrMinorUnits.TryMultiplyQuantityExact` and `TryRound` fail closed whenever fractional minor units occur.
4. **Retention Policy**: Clarify DB storage/release conditions vs `Agreement.RetentionPct` (`5.00m` default) on milestone claim deduction vs separate retention release claim.
