import fs from "fs";

const root = "c:/Projects/buildzync-workspace/buildzync-backend-dotnet/docs/database";
const manifest = JSON.parse(fs.readFileSync(`${root}/v32-model-manifest.json`, "utf8"));
const batchOf = new Map([
  ["01", "B0"], ["02", "B0"], ["07", "B0"],
  ["44", "B1"], ["53", "B1"], ["54", "B1"], ["55", "B1"], ["95", "B1"],
  ["03", "B2"], ["51", "B2"],
  ["04", "B3"], ["05", "B3"], ["06", "B3"],
  ["08", "B4"], ["09", "B4"], ["10", "B4"], ["56", "B4"], ["57", "B4"],
  ["11", "B5"], ["12", "B5"], ["13", "B5"], ["14", "B5"], ["15", "B5"], ["16", "B5"], ["58", "B5"], ["59", "B5"], ["60", "B5"],
  ["17", "B6"], ["18", "B6"], ["19", "B6"], ["20", "B6"], ["21", "B6"], ["22", "B6"], ["23", "B6"], ["61", "B6"], ["62", "B6"], ["63", "B6"], ["64", "B6"],
  ["24", "B7"], ["25", "B7"], ["26", "B7"], ["27", "B7"], ["65", "B7"], ["66", "B7"], ["84", "B7"],
  ["28", "B8"], ["29", "B8"], ["30", "B8"], ["31", "B8"], ["32", "B8"], ["67", "B8"], ["68", "B8"], ["69", "B8"], ["70", "B8"],
  ["35", "B9"], ["36", "B9"], ["37", "B9"], ["38", "B9"], ["39", "B9"], ["40", "B9"], ["41", "B9"], ["42", "B9"], ["71", "B9"], ["72", "B9"], ["77", "B9"], ["78", "B9"], ["79", "B9"], ["80", "B9"], ["85", "B9"],
  ["33", "B10"], ["34", "B10"], ["73", "B10"], ["74", "B10"], ["75", "B10"], ["76", "B10"],
  ["43", "B11"], ["45", "B11"], ["46", "B11"], ["48", "B11"], ["49", "B11"], ["50", "B11"], ["52", "B11"], ["81", "B11"], ["82", "B11"], ["83", "B11"], ["87", "B11"], ["88", "B11"],
  ["86", "B12"], ["89", "B12"], ["90", "B12"], ["91", "B12"], ["92", "B12"], ["93", "B12"], ["94", "B12"],
  ["47", "B13"],
  ["96", "B14"], ["97", "B14"], ["98", "B14"],
]);
const rows = [...manifest.tables];
rows.push({ id: "47", table: "company_ai_doc_chunks", status: "BLOCKED_PGVECTOR", featureOwner: "Dev2" });
rows.sort((a, b) => a.id.localeCompare(b.id));
if (rows.length !== 98) throw new Error(`table rows ${rows.length}`);

const coverage = ["# v3.2 table coverage", "", "Source: Database/ER v3.2 data dictionary. 98 tables, 1180 columns, 292 foreign keys. This file records the EF model. It is not a migration approval or a PostgreSQL execution record.", "", "Global foreign-key default, approved by the project owner on 20 November 2026: an undocumented delete action is PostgreSQL `ON DELETE NO ACTION`. Explicit dictionary actions override that default.", "", "| Measure | Count |", "|---|---:|", "| Proposed tables | 98 |", `| Mapped | ${manifest.mapped.length} |`, "| Blocked by pgvector | 1 |", `| Configured foreign keys | ${manifest.foreignKeys.length} |`, "", "## Tables", "", "| ID | Table | Batch | Status | Feature owner |", "|---|---|---|---|---|"];
for (const row of rows) coverage.push(`| ${row.id} | \`${row.table}\` | ${batchOf.get(row.id)} | ${row.status} | ${row.featureOwner} |`);
const unspecified = manifest.tables.flatMap((table) => table.columns.filter((column) => column.nullabilityUnspecified).map((column) => `\`${table.table}.${column.name}\``));
const unresolved = manifest.tables.flatMap((table) => (table.unresolvedUniques ?? []).map((item) => `\`${table.table}\`: ${item}`));
coverage.push("", "## Unspecified nullability", "", "These columns do not say `NOT NULL` or `NULL`. They are mapped as optional.", "");
for (const item of unspecified) coverage.push(`- ${item}`);
coverage.push("", "## Unresolved uniqueness text", "", "These notes do not use physical column names, so no index was created from them.", "");
for (const item of unresolved) coverage.push(`- ${item}`);
fs.writeFileSync(`${root}/v32-coverage.md`, coverage.join("\n") + "\n");

const matrix = ["# Foreign-key decision matrix", "", "Date: 20 November 2026. Default: project-owner-approved `ON DELETE NO ACTION` where the v3.2 dictionary does not state a delete action. Explicit cascade text overrides the default. A review flag does not change the action.", "", "| FK | Target | Documented action | Effective action | Review | Reason |", "|---|---|---|---|---|---|"];
for (const fk of manifest.foreignKeys) matrix.push(`| \`${fk.id}\` | \`${fk.target}.${fk.targetColumn}\` | ${fk.documented ?? "Not stated"} | ${fk.effective} | ${fk.review} | ${fk.reason} |`);
matrix.push("| `company_ai_doc_chunks.doc_id` | `company_ai_knowledge_docs.id` | CASCADE | Not configured | BLOCKED_PGVECTOR | The table is not mapped because `embedding` is `vector(1536)`. |");
matrix.push("| `company_ai_doc_chunks.vault_id` | `company_ai_vaults.id` | Not stated | Not configured | BLOCKED_PGVECTOR | The table is not mapped because `embedding` is `vector(1536)`. |");
matrix.push("| `company_ai_doc_chunks.org_id` | `organisations.id` | Not stated | Not configured | BLOCKED_PGVECTOR | The table is not mapped because `embedding` is `vector(1536)`. |");
fs.writeFileSync(`${root}/fk-decision-matrix.md`, matrix.join("\n") + "\n");

const migrationNames = { B0: "InitialIdentityOrganisationProject", B1: "AddIdentityAuthenticationFoundation", B2: "AddPortfolioItemsAndServiceCategories", B3: "AddStaffAndSavedContractors", B4: "AddProjectAccessAndHistory", B5: "AddTenderQuotationsAndAgreements", B6: "AddExecutionTasksAndInspections", B7: "AddWorkforceAndDailyEvidence", B8: "AddProcurementAndReceipts", B9: "AddCommercialDocumentsAndHandover", B10: "AddClaimsPaymentsAndAdjustments", B11: "AddAdministrationFilesAndAudit", B12: "AddAiJobOutputs", B13: "AddAiDocumentChunks", B14: "AddOptionalModelLineage" };
const proposal = ["# Migration proposal manifest", "", "No migration file was generated. The snapshot still describes the B0/B1 chain. The runtime model is intentionally ahead of that snapshot.", "", "Running `dotnet ef migrations add` against the current model would put all 87 tables that are absent from the snapshot into one migration. Review should approve the slices below. Generating a slice needs a separate authorization.", "", "| Batch | Tables | Migration state | Proposed name |", "|---|---|---|---|"];
for (const batch of Object.keys(migrationNames)) {
  const count = rows.filter((row) => batchOf.get(row.id) === batch).length;
  const state = batch === "B0" || batch === "B1" ? "Generated and previously applied on the disposable database" : batch === "B13" ? "Blocked by pgvector" : "Proposal only";
  proposal.push(`| ${batch} | ${count} | ${state} | \`${migrationNames[batch]}\` |`);
}
proposal.push("", "The proposed slices add tables, keys, indexes, and checks. They do not alter the B0 or B1 tables. Do not apply them to `buildzync_dev` or `buildzync_migration_test`.", "", "Circular inserts stay valid with `NO ACTION`. Create the optional side first, then set the back-reference. The pairs are `users.organisation_id` (optional) with `organisations.owner_pm_user_id` (required), `quotations.tender_invitation_id` (required) with `tender_invitations.submitted_quotation_id` (optional), and `decision_options.decision_item_id` (required) with `owner_decision_items.selected_option_id` (optional). Self-references `quotations.supersedes_quotation_id`, `project_tasks.rectification_subtask_id`, and `contract_adjustment_entries.reverses_entry_id` are optional.", "");
fs.writeFileSync(`${root}/migration-proposal.md`, proposal.join("\n") + "\n");
fs.mkdirSync(`${root}/decisions`, { recursive: true });
fs.writeFileSync(`${root}/decisions/2026-11-20-fk-delete-default.md`, `# FK delete default

Date: 20 November 2026
Approver: project owner
Scope: BuildZync v3.2 foreign keys whose delete action is not written in the data dictionary.

Effective rule: PostgreSQL \`ON DELETE NO ACTION\`, configured in EF Core as \`DeleteBehavior.NoAction\`.

Overrides:

- \`organisation_portfolio_items.org_id\` remains \`ON DELETE CASCADE\` because the dictionary says cascade delete with the organisation.
- \`quotation_line_items.quotation_id\` remains \`ON DELETE CASCADE\` because the dictionary says cascade delete on quotation removal.
- \`company_ai_doc_chunks.doc_id\` is an explicit cascade in the dictionary. It is not configured because the table is blocked by pgvector.

This decision does not approve the 98-table schema, a migration, or a database update. B0 and B1 foreign keys stay \`NO ACTION\`.

Review flags in \`fk-decision-matrix.md\` mark finance, legal, audit, approval, and project relationships whose deletion would be operationally sensitive. The approved action for those relationships is still \`NO ACTION\` unless the dictionary states cascade.
`);
fs.writeFileSync(`${root}/schema-blockers.md`, `# Schema blocker register

Updated 20 November 2026 after the approved \`NO ACTION\` default. A missing delete action is no longer a blocker.

| Item | Status | Why it remains open |
|---|---|---|
| \`company_ai_doc_chunks\` | BLOCKED_PGVECTOR | \`embedding vector(1536)\` needs pgvector. It is not installed and was not created. |
| \`contractor_reviews\` ratings | Mapped optional | The dictionary gives a 1–5 check and does not say \`NOT NULL\`. Nullability was not invented as required. |
| \`tender_invitation_documents\` uniqueness | Index not created | The note says \`UNIQUE(invite,file)\` and does not name the physical columns. |
| \`purchase_order_lines\` uniqueness | Index not created | The note says \`UNIQUE(PO,item_code)\` and does not name \`purchase_order_id\`. |
| \`daily_site_reports\` alias | Resolved by section 7.2 | The physical unique index is mapped. |
| Tax, rounding, retention, legal evidence, activation | OPEN_POLICY | Storage columns are mapped. No tax, purge, or activation rule was added. |
| Dev2 feature behavior | Not this task | Dev2 still owns Active-to-Handover and Admin API behavior. This run mapped persistence only. |
`);
console.log("docs", rows.length, manifest.foreignKeys.length, unspecified.length, unresolved.length);
