import fs from "fs";
import path from "path";

const root = "c:/Projects/buildzync-workspace/buildzync-backend-dotnet";
const dictPath = "c:/Projects/buildzync-workspace/buildzync-second-brain/03_er/database-v3.2/BuildZync_Database_and_ER_v3.2_Final_Corrected.md";
const inventoryPath = "c:/Projects/buildzync-workspace/buildzync-second-brain/03_er/database-v3.2/BuildZync_Database_v3.2_Table_Inventory.csv";
const fkPath = "c:/Projects/buildzync-workspace/buildzync-second-brain/03_er/database-v3.2/BuildZync_Database_v3.2_Foreign_Keys.csv";

const existing = {
  users: ["User", "Identity"],
  organisations: ["Organisation", "Organisations"],
  projects: ["Project", "Projects"],
  organisation_portfolio_items: ["OrganisationPortfolioItem", "Organisations"],
  service_categories: ["ServiceCategory", "ReferenceData"],
  organisation_memberships: ["OrganisationMembership", "Organisations"],
  auth_sessions: ["AuthSession", "Identity"],
  auth_challenges: ["AuthChallenge", "Identity"],
  account_restriction_records: ["AccountRestrictionRecord", "AdminGovernance"],
  user_external_identities: ["UserExternalIdentity", "Identity"],
};

const dev1Domains = new Set([
  "Identity, authentication and contractor organisations",
  "Projects, ownership and private invitation links",
  "Tender, BOQ quotations and agreements",
]);

const moduleByDomain = {
  "Identity, authentication and contractor organisations": "Organisations",
  "Projects, ownership and private invitation links": "Projects",
  "Tender, BOQ quotations and agreements": "Tender",
  "Execution, tasks, inspection and RFIs": "Execution",
  "Site workforce, attendance and daily evidence": "Workforce",
  "Materials, external procurement and receipts": "Procurement",
  "Commercial events, documents, decisions and handover": "Commercial",
  "Administration, AI, notifications and audit": "Administration",
};

const identityTables = new Set(["users", "auth_sessions", "auth_challenges", "user_external_identities"]);
const hazardTokens = ["payment", "invoice", "claim", "adjustment", "agreement", "signature", "audit", "verification", "restriction", "handover", "variation", "quotation", "membership", "assignment", "project"];
const partials = {
  ai_feature_configs: [{ columns: ["feature_code"], filter: "org_id IS NULL", unique: true }],
  ai_model_versions: [{ columns: ["model_key", "model_version"], filter: "org_id IS NULL", unique: true }],
};
const extraChecks = {
  quotation_line_items: [["ck_boq_amount_nonnegative", "amount_minor_units IS NULL OR amount_minor_units >= 0"]],
  task_dependencies: [["ck_task_dependency_not_self", "task_id <> depends_on_task_id"]],
};

function singular(token) {
  const keep = new Set(["status", "address", "process", "analysis", "series", "species", "history"]);
  if (keep.has(token)) return token;
  if (token.endsWith("ies") && token.length > 4) return token.slice(0, -3) + "y";
  if (/(sses|ches|shes|xes|zes)$/.test(token)) return token.slice(0, -2);
  if (token.endsWith("s") && !token.endsWith("ss")) return token.slice(0, -1);
  return token;
}

function className(table) {
  if (existing[table]) return existing[table][0];
  return table.split("_").map(singular).map((part) => part[0].toUpperCase() + part.slice(1)).join("");
}

function propName(column) {
  const name = column.split("_").map((part) => part[0].toUpperCase() + part.slice(1)).join("");
  return ["Event", "Class", "Namespace", "Operator", "Object", "String", "Default", "Base", "Checked", "Value", "Property"].includes(name) ? name + "Value" : name;
}

function moduleFor(table, domain) {
  if (existing[table]) return existing[table][1];
  if (identityTables.has(table)) return "Identity";
  if (table.startsWith("ai_") || table.startsWith("company_ai_")) return "Administration";
  return moduleByDomain[domain] ?? "Administration";
}

function featureOwner(table) {
  if (table.table === "user_external_identities" || table.table === "service_categories") return "Dev1";
  if (table.table.startsWith("ai_") || table.table.startsWith("company_ai_")) return "Dev2";
  return dev1Domains.has(table.domain) ? "Dev1" : "Dev2";
}

function parseCsv(file) {
  const text = fs.readFileSync(file, "utf8").replace(/^\uFEFF/, "");
  const rows = [];
  let row = [];
  let cell = "";
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    const char = text[i];
    if (quoted) {
      if (char === '"') {
        if (text[i + 1] === '"') { cell += '"'; i++; }
        else quoted = false;
      } else cell += char;
    } else if (char === '"') quoted = true;
    else if (char === ",") { row.push(cell); cell = ""; }
    else if (char === "\n") { row.push(cell); rows.push(row); row = []; cell = ""; }
    else if (char !== "\r") cell += char;
  }
  if (cell.length || row.length) { row.push(cell); rows.push(row); }
  const header = rows.shift();
  return rows.filter((item) => item.length === header.length).map((item) => Object.fromEntries(header.map((name, index) => [name, item[index]])));
}

function splitRow(line) {
  return line.trim().replace(/^\|/, "").replace(/\|$/, "").split("|").map((part) => part.trim());
}

function parseDictionary(text) {
  let domain = null;
  const tables = [];
  let current = null;
  for (const line of text.split(/\r?\n/)) {
    const domainMatch = line.match(/^### 4\.\d+ (.+)/);
    if (domainMatch) { domain = domainMatch[1].trim(); continue; }
    const header = line.match(/^#### T(\d+) — `([a-z0-9_]+)`/);
    if (header) {
      if (current) tables.push(current);
      current = { id: header[1].padStart(2, "0"), table: header[2], domain, columns: [] };
      continue;
    }
    if (current && line.startsWith("| `")) {
      const parts = splitRow(line);
      if (parts.length < 4 || parts[0] === "Column") continue;
      current.columns.push({ name: parts[0].replace(/`/g, ""), pg: parts[1].replace(/`/g, "").replace(/\*\*/g, ""), rule: parts[2], notes: parts[3] ?? "" });
    } else if (current && line.startsWith("### ")) {
      tables.push(current);
      current = null;
    }
  }
  if (current) tables.push(current);
  return tables;
}

function nullability(column) {
  const rule = column.rule;
  if (/PRIMARY KEY/i.test(rule) || /^PK$/i.test(rule.trim())) return false;
  if (/NOT NULL/i.test(rule)) return false;
  if (/NULLABLE|\bNULL\b|optional/i.test(rule)) return true;
  if (/\bDEFAULT\b/i.test(rule)) return false;
  return true;
}

function defaultValue(rule) {
  const match = rule.match(/DEFAULT\s+('(?:[^']*)'|FALSE|TRUE|\{\}|-?\d+(?:\.\d+)?|[A-Za-z][A-Za-z0-9_]*)/i);
  if (!match) return null;
  const raw = match[1];
  const upper = raw.toUpperCase();
  if (upper === "FALSE") return { kind: "bool", value: false };
  if (upper === "TRUE") return { kind: "bool", value: true };
  if (raw === "{}") return { kind: "json", value: "{}" };
  if (raw.startsWith("'") || /^[A-Za-z]/.test(raw)) return { kind: "string", value: raw.replace(/^'|'$/g, "") };
  if (raw.includes(".")) return { kind: "decimal", value: raw };
  return { kind: "int", value: Number(raw) };
}

function parseType(pg) {
  const text = pg.trim();
  const upper = text.toUpperCase();
  if (upper.startsWith("VARCHAR(")) return { kind: "string", length: Number(text.match(/\((\d+)\)/)[1]), store: null };
  if (upper.startsWith("CHAR(")) {
    const length = Number(text.match(/\((\d+)\)/)[1]);
    return { kind: "string", length, store: `char(${length})` };
  }
  if (upper === "TEXT") return { kind: "string", length: null, store: "text" };
  if (upper === "BOOLEAN") return { kind: "bool", store: null };
  if (upper === "INT") return { kind: "int", store: null };
  if (upper === "BIGINT") return { kind: "long", store: "bigint" };
  const numeric = upper.match(/^NUMERIC\((\d+),\s*(\d+)\)$/);
  if (numeric) return { kind: "decimal", precision: Number(numeric[1]), scale: Number(numeric[2]), store: `numeric(${numeric[1]},${numeric[2]})` };
  if (upper === "DATE") return { kind: "date", store: "date" };
  if (upper === "TIME") return { kind: "time", store: "time" };
  if (upper === "TIMESTAMPTZ") return { kind: "timestamp", store: "timestamptz" };
  if (upper === "JSONB") return { kind: "json", store: "jsonb" };
  if (upper.startsWith("VECTOR(")) return { kind: "vector", store: text.toLowerCase() };
  return { kind: "unknown", store: text };
}

function fkTarget(column) {
  const match = column.rule.match(/FK\s*(?:->\s*)?([a-z_][a-z0-9_]*)\.([a-z_][a-z0-9_]*)/i);
  return match ? { table: match[1], column: match[2] } : null;
}

function checkSql(column, nullable) {
  const rule = column.rule;
  const name = column.name;
  if (!/CHECK/i.test(rule) && !/BETWEEN/i.test(rule)) return null;
  const between = rule.match(/BETWEEN\s+(\d+)\s+AND\s+(\d+)/i);
  if (between) {
    const sql = `${name} BETWEEN ${between[1]} AND ${between[2]}`;
    return nullable ? `${name} IS NULL OR (${sql})` : sql;
  }
  const range = rule.match(/CHECK\s+(\d+)\s*\.\.\s*(\d+)/i);
  if (range) {
    const sql = `${name} >= ${range[1]} AND ${name} <= ${range[2]}`;
    return nullable ? `${name} IS NULL OR (${sql})` : sql;
  }
  if (/0\s*<=\s*[a-z0-9_]+\s*<=\s*1/i.test(rule)) {
    const sql = `${name} >= 0 AND ${name} <= 1`;
    return nullable ? `${name} IS NULL OR (${sql})` : sql;
  }
  const literal = rule.match(/CHECK\s+[a-z0-9_]+\s*=\s*'([^']+)'/i);
  if (literal) return `${name} = '${literal[1]}'`;
  const compare = rule.match(/CHECK\s*(?:[a-z0-9_]+\s*)?(>=|>|<=|<)\s*(-?\d+)/i);
  if (compare) {
    const sql = `${name} ${compare[1]} ${compare[2]}`;
    return nullable || /if present|if priced/i.test(rule) ? `${name} IS NULL OR ${sql}` : sql;
  }
  return null;
}

function columnUniques(text, names) {
  const found = [];
  const unresolved = [];
  const patterns = [/UNIQUE\s*\(([^)]+)\)/gi, /Unique constraint on \(([^)]+)\)/gi, /Unique on \(([^)]+)\)/gi, /uniqueness is \(([^)]+)\)/gi];
  for (const pattern of patterns) {
    for (const match of text.matchAll(pattern)) {
      const cols = match[1].split(",").map((part) => part.trim().replace(/`/g, ""));
      if (cols.every((col) => names.has(col))) found.push(cols);
      else unresolved.push(match[0]);
    }
  }
  return { found, unresolved };
}

function parseIndexAppendix(text) {
  const indexes = [];
  let inSection = false;
  for (const line of text.split(/\r?\n/)) {
    if (line.startsWith("### 7.2")) { inSection = true; continue; }
    if (inSection && line.startsWith("## ")) break;
    if (!inSection || !line.startsWith("| `")) continue;
    const parts = splitRow(line);
    const spec = parts[1];
    for (const match of spec.matchAll(/(UNIQUE|INDEX)\(([^)]+)\)/gi)) {
      const columns = [];
      const descending = [];
      let ok = true;
      for (const raw of match[2].split(",").map((part) => part.trim())) {
        const bits = raw.split(/\s+/);
        if (!/^[a-z_][a-z0-9_]*$/.test(bits[0])) { ok = false; break; }
        columns.push(bits[0]);
        descending.push(bits[1]?.toUpperCase() === "DESC");
      }
      if (ok) indexes.push({ table: parts[0].replace(/`/g, ""), unique: match[1].toUpperCase() === "UNIQUE", columns, descending, filter: null });
    }
  }
  return indexes;
}

function clr(parsed, nullable) {
  const map = { string: "string", json: "string", bool: "bool", int: "int", long: "long", decimal: "decimal", date: "DateOnly", time: "TimeOnly", timestamp: "DateTimeOffset" };
  const type = map[parsed.kind];
  return nullable && type !== "string" ? `${type}?` : nullable ? "string?" : type;
}

function literal(parsed, value) {
  if (!value) return null;
  if (value.kind === "bool") return value.value ? "true" : "false";
  if (value.kind === "string" || value.kind === "json") return JSON.stringify(value.value);
  if (value.kind === "int") {
    if (parsed.kind === "long") return `${value.value}L`;
    if (parsed.kind === "decimal") return `${value.value}m`;
    return String(value.value);
  }
  if (value.kind === "decimal") return `${value.value}m`;
  return null;
}

function emitEntity(table) {
  const lines = [`namespace BuildZync.Domain.Modules.${table.module};`, "", `public class ${table.className}`, "{"];
  for (const column of table.columns) {
    if (column.initializer != null) lines.push(`    public ${column.clr} ${column.property} { get; set; } = ${column.initializer};`);
    else if (column.clr === "string") lines.push(`    public required string ${column.property} { get; set; }`);
    else lines.push(`    public ${column.clr} ${column.property} { get; set; }`);
    lines.push("");
  }
  if (lines.at(-1) === "") lines.pop();
  lines.push("}", "");
  return lines.join("\n");
}

function emitConfiguration(table) {
  const modules = [...new Set(table.columns.filter((column) => column.fk).map((column) => column.fk.module))].filter((name) => name !== table.module).sort();
  const lines = [
    "using Microsoft.EntityFrameworkCore;",
    "using Microsoft.EntityFrameworkCore.Metadata.Builders;",
    `using BuildZync.Domain.Modules.${table.module};`,
    ...modules.map((name) => `using BuildZync.Domain.Modules.${name};`),
    "",
    "namespace BuildZync.Infrastructure.Persistence.Configurations;",
    "",
    `public class ${table.className}Configuration : IEntityTypeConfiguration<${table.className}>`,
    "{",
    `    public void Configure(EntityTypeBuilder<${table.className}> builder)`,
    "    {",
  ];
  if (table.checks.length) {
    lines.push(`        builder.ToTable("${table.table}", table =>`);
    lines.push("        {");
    for (const [name, sql] of table.checks) lines.push(`            table.HasCheckConstraint("${name}", "${sql}");`);
    lines.push("        });");
  } else lines.push(`        builder.ToTable("${table.table}");`);
  lines.push("");
  const pk = table.columns.find((column) => column.pk);
  lines.push(`        builder.HasKey(row => row.${pk.property});`);
  lines.push("");
  for (const column of table.columns) {
    let call = `        builder.Property(row => row.${column.property}).HasColumnName("${column.name}")`;
    if (column.parsed.length) call += `.HasMaxLength(${column.parsed.length})`;
    if (column.parsed.store) call += `.HasColumnType("${column.parsed.store}")`;
    if (column.parsed.kind === "decimal") call += `.HasPrecision(${column.parsed.precision}, ${column.parsed.scale})`;
    if (column.defaultValue && column.parsed.kind !== "json") call += `.HasDefaultValue(${column.initializer})`;
    else if (column.defaultValue?.kind === "json") call += `.HasDefaultValue(${JSON.stringify(column.defaultValue.value)})`;
    if (!column.nullable && (column.parsed.kind === "string" || column.parsed.kind === "json")) call += ".IsRequired()";
    if (column.name === "row_version") call += ".IsConcurrencyToken()";
    lines.push(call + ";");
    if (column.fk) {
      const principal = column.fk.column === "id" ? "" : `.HasPrincipalKey(principal => principal.${propName(column.fk.column)})`;
      lines.push(`        builder.HasOne<${column.fk.className}>().WithMany().HasForeignKey(row => row.${column.property})${principal}.IsRequired(${column.nullable ? "false" : "true"}).OnDelete(DeleteBehavior.${column.delete});`);
    }
  }
  for (const index of table.indexes) {
    const unique = index.unique ? ".IsUnique()" : "";
    if (index.columns.length === 1 && !index.filter) {
      const descending = index.descending[0] ? ".IsDescending(true)" : "";
      lines.push(`        builder.HasIndex(row => row.${propName(index.columns[0])})${unique}${descending};`);
    } else {
      const anonymous = index.columns.map((name) => `row.${propName(name)}`).join(", ");
      const descending = index.descending.some(Boolean) ? `.IsDescending(${index.descending.map((flag) => flag ? "true" : "false").join(", ")})` : "";
      const filter = index.filter ? `.HasFilter("${index.filter}")` : "";
      lines.push(`        builder.HasIndex(row => new { ${anonymous} })${unique}${descending}${filter};`);
    }
  }
  lines.push("    }", "}", "");
  return lines.join("\n");
}

const inventory = new Set(parseCsv(inventoryPath).map((row) => row.table_name));
const fkCsv = parseCsv(fkPath);
const text = fs.readFileSync(dictPath, "utf8");
const parsedTables = parseDictionary(text);
const appendix = parseIndexAppendix(text);
const problems = [];
const prepared = parsedTables.map((table) => {
  if (!inventory.has(table.table)) problems.push(`missing inventory ${table.table}`);
  let blocked = null;
  const columns = table.columns.map((column) => {
    const parsed = parseType(column.pg);
    if (parsed.kind === "vector") blocked = "BLOCKED_PGVECTOR";
    else if (parsed.kind === "unknown") { blocked = "BLOCKED_OTHER_SCHEMA_DECISION"; problems.push(`unknown type ${table.table}.${column.name} ${column.pg}`); }
    const nullable = nullability(column);
    return { ...column, parsed, nullable, nullabilityUnspecified: !(/PRIMARY KEY/i.test(column.rule) || /^PK$/i.test(column.rule.trim()) || /NOT NULL|NULLABLE|\bNULL\b|optional|\bDEFAULT\b/i.test(column.rule)), property: propName(column.name), pk: /PRIMARY KEY/i.test(column.rule) || /^PK$/i.test(column.rule.trim()) };
  });
  if (!columns.some((column) => column.pk)) { problems.push(`no pk ${table.table}`); blocked ??= "BLOCKED_STRUCTURAL_CONFLICT"; }
  return { ...table, columns, blocked, className: className(table.table), module: moduleFor(table.table, table.domain) };
});

const byName = Object.fromEntries(prepared.map((table) => [table.table, table]));
const dictPairs = new Set();
for (const table of prepared) {
  const names = new Set(table.columns.map((column) => column.name));
  const blob = table.columns.map((column) => `${column.rule} ${column.notes}`).join(" ");
  const parsedUniques = columnUniques(blob, names);
  table.unresolvedUniques = parsedUniques.unresolved;
  const singles = [];
  for (const column of table.columns) {
    column.defaultValue = defaultValue(column.rule);
    column.initializer = column.parsed.kind === "vector" || column.parsed.kind === "unknown" ? null : literal(column.parsed, column.defaultValue);
    if (column.parsed.kind !== "vector" && column.parsed.kind !== "unknown") column.clr = clr(column.parsed, column.nullable);
    const target = fkTarget(column);
    if (target) { dictPairs.add(`${table.table}|${column.name}|${target.table}`); column.fkDecl = target; column.cascade = /cascade/i.test(`${column.rule} ${column.notes}`); }
    if (/\bUNIQUE\b/i.test(column.rule) && !/UNIQUE\s*\(/i.test(column.rule)) singles.push([column.name]);
    column.check = column.parsed.kind === "vector" || column.parsed.kind === "unknown" ? null : checkSql(column, column.nullable);
  }
  table.composites = [...parsedUniques.found, ...singles];
}

const csvPairs = new Set(fkCsv.map((row) => `${row.child_table}|${row.fk_column}|${row.referenced_table}`));
const csvOnly = [...csvPairs].filter((pair) => !dictPairs.has(pair));
const dictOnly = [...dictPairs].filter((pair) => !csvPairs.has(pair));
console.log(`inventory=${inventory.size} dictionary=${parsedTables.length} columns=${prepared.reduce((sum, table) => sum + table.columns.length, 0)} fk_csv=${fkCsv.length} fk_dict=${dictPairs.size} csv_only=${csvOnly.length} dict_only=${dictOnly.length}`);
for (const item of csvOnly) console.log(" csv-only", item);
for (const item of dictOnly) console.log(" dict-only", item);
console.log("problems", problems.length);
for (const problem of problems) console.log(" ", problem);

for (const pair of csvOnly) {
  const [child, columnName, target] = pair.split("|");
  const table = byName[child];
  const column = table?.columns.find((item) => item.name === columnName);
  if (table && column && byName[target]) {
    column.fkDecl = { table: target, column: "id" };
    column.cascade = /cascade/i.test(`${column.rule} ${column.notes}`);
    console.log(" reconciled csv fk", pair);
  } else problems.push(`unreconciled fk ${pair}`);
}

let blockedTables = new Set(prepared.filter((table) => table.blocked).map((table) => table.table));
let changed = true;
while (changed) {
  changed = false;
  for (const table of prepared) {
    if (table.blocked) continue;
    for (const column of table.columns) {
      if (column.fkDecl && blockedTables.has(column.fkDecl.table)) {
        table.blocked = "BLOCKED_STRUCTURAL_CONFLICT";
        table.blockReason = `References unmapped table ${column.fkDecl.table}`;
        blockedTables.add(table.table);
        changed = true;
        break;
      }
    }
  }
}

for (const table of prepared) {
  if (table.blocked) continue;
  const indexes = [];
  const seen = new Set();
  const names = new Set(table.columns.map((column) => column.name));
  const addIndex = (index) => {
    const key = `${index.columns.join(",")}|${index.unique}|${index.filter ?? ""}`;
    if (seen.has(key) || !index.columns.every((col) => names.has(col))) return;
    seen.add(key);
    indexes.push(index);
  };
  for (const cols of table.composites) addIndex({ columns: cols, unique: true, descending: cols.map(() => false), filter: null });
  for (const index of appendix.filter((item) => item.table === table.table)) addIndex(index);
  for (const partial of partials[table.table] ?? []) {
    indexes.push({ columns: partial.columns, unique: true, descending: partial.columns.map(() => false), filter: partial.filter });
  }
  table.indexes = indexes;
  table.checks = table.columns.filter((column) => column.check).map((column) => [`ck_${table.table}_${column.name}`.slice(0, 63), column.check]);
  for (const extra of extraChecks[table.table] ?? []) if (!table.checks.some((item) => item[1] === extra[1])) table.checks.push(extra);
  for (const column of table.columns) {
    if (!column.fkDecl) continue;
    if (column.fkDecl.column !== "id") console.log(" non-id fk", `${table.table}.${column.name}->${column.fkDecl.table}.${column.fkDecl.column}`);
    if (!/^[a-z_][a-z0-9_]*$/.test(column.fkDecl.column)) { table.blocked = "BLOCKED_STRUCTURAL_CONFLICT"; table.blockReason = `Non-physical FK target ${column.fkDecl.column}`; continue; }
    const principal = byName[column.fkDecl.table];
    column.fk = { className: principal.className, module: principal.module, column: column.fkDecl.column, table: column.fkDecl.table };
    column.delete = column.cascade ? "Cascade" : "NoAction";
  }
}

const mapped = prepared.filter((table) => !table.blocked);
const blocked = prepared.filter((table) => table.blocked);
const fresh = mapped.filter((table) => !existing[table.table]);
console.log("mapped", mapped.length, "new", fresh.length, "blocked", blocked.map((table) => `${table.id}:${table.table}:${table.blocked}`).join(", "));

const names = fresh.map((table) => table.className);
const duplicates = names.filter((name, index) => names.indexOf(name) !== index);
if (duplicates.length) { console.log("duplicate classes", duplicates); process.exit(1); }

for (const table of fresh) {
  const entityPath = path.join(root, "src", "BuildZync.Domain", "Modules", table.module, `${table.className}.cs`);
  const configPath = path.join(root, "src", "BuildZync.Infrastructure", "Persistence", "Configurations", `${table.className}Configuration.cs`);
  fs.mkdirSync(path.dirname(entityPath), { recursive: true });
  fs.writeFileSync(entityPath, emitEntity(table));
  fs.writeFileSync(configPath, emitConfiguration(table));
}

const manifest = {
  proposedTables: 98,
  columnCount: prepared.reduce((sum, table) => sum + table.columns.length, 0),
  mapped: mapped.map((table) => table.table),
  blocked: blocked.map((table) => ({ id: table.id, table: table.table, status: table.blocked, reason: table.blockReason ?? table.blocked })),
  tables: mapped.map((table) => ({
    id: table.id,
    table: table.table,
    className: table.className,
    module: table.module,
    domain: table.domain,
    featureOwner: featureOwner(table),
    unresolvedUniques: table.unresolvedUniques ?? [],
    status: existing[table.table] ? "ALREADY_MAPPED" : "NEWLY_MAPPED",
    checks: table.checks,
    indexes: table.indexes,
    columns: table.columns.map((column) => ({
      name: column.name, property: column.property, clr: column.clr, store: column.parsed.store, length: column.parsed.length ?? null,
      precision: column.parsed.precision ?? null, scale: column.parsed.scale ?? null, nullable: column.nullable, nullabilityUnspecified: column.nullabilityUnspecified, pk: column.pk,
      concurrency: column.name === "row_version", money: column.name.endsWith("_minor_units") || column.name.endsWith("_lkr"),
    })),
  })),
  foreignKeys: [],
};
for (const table of mapped) {
  for (const column of table.columns.filter((item) => item.fk)) {
    const hazard = hazardTokens.some((token) => table.table.includes(token) || column.fk.table.includes(token));
    manifest.foreignKeys.push({
      id: `${table.table}.${column.name}`, table: table.table, column: column.name, property: column.property,
      target: column.fk.table, targetColumn: column.fk.column,
      documented: column.delete === "Cascade" ? "CASCADE" : null,
      effective: column.delete === "Cascade" ? "CASCADE" : "NO ACTION",
      deleteBehavior: column.delete,
      reason: column.delete === "Cascade" ? "Explicit dictionary cascade." : "Project-owner-approved global FK default, 20 November 2026.",
      review: column.delete === "Cascade" || hazard ? "EXPLICIT_REVIEW" : "APPROVED_DEFAULT",
      hazard,
    });
  }
}
fs.mkdirSync(path.join(root, "docs", "database"), { recursive: true });
fs.writeFileSync(path.join(root, "docs", "database", "v32-model-manifest.json"), JSON.stringify(manifest, null, 2));
console.log("fk configured", manifest.foreignKeys.length);

const docs = path.join(root, "docs", "database");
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
const missingBatch = prepared.filter((table) => !batchOf.has(table.id));
if (missingBatch.length) { console.log("missing batch", missingBatch.map((table) => table.id)); process.exit(1); }

const coverage = ["# v3.2 table coverage", "", "Source: Database/ER v3.2 data dictionary, 98 tables, 1180 columns, 292 foreign keys. This file records the EF model. It is not approval to migrate or a PostgreSQL execution record.", "", "Global foreign-key default, approved by the project owner on 20 November 2026: an undocumented delete action is PostgreSQL `ON DELETE NO ACTION`. Explicit dictionary actions override that default.", "", "| Measure | Count |", "|---|---:|", `| Proposed tables | 98 |`, `| Mapped | ${mapped.length} |`, `| Blocked | ${blocked.length} |`, `| Configured foreign keys | ${manifest.foreignKeys.length} |`, "", "## Tables", "", "| ID | Table | Batch | Status | Feature owner |", "|---|---|---|---|---|"];
for (const table of [...prepared].sort((a, b) => a.id.localeCompare(b.id))) {
  const status = table.blocked ?? (existing[table.table] ? "ALREADY_MAPPED" : "NEWLY_MAPPED");
  coverage.push(`| ${table.id} | \`${table.table}\` | ${batchOf.get(table.id)} | ${status} | ${featureOwner(table)} |`);
}
coverage.push("", "## Blocked", "", "| ID | Table | Reason |", "|---|---|---|", "| 47 | `company_ai_doc_chunks` | `embedding` is `vector(1536)`. pgvector is not installed and is not an available extension. The column was not replaced. The table's other columns and its documented `doc_id` cascade were not partially mapped. |", "", "## Unspecified nullability", "", "These columns do not say `NOT NULL` or `NULL`. They are mapped as optional. That is a physical reading of the missing nullability marker, not a decision that a rating may be omitted in the product.", "");
for (const table of prepared) for (const column of table.columns.filter((item) => item.nullabilityUnspecified)) coverage.push(`- \`${table.table}.${column.name}\``);
coverage.push("", "## Unresolved uniqueness text", "", "These notes name a uniqueness rule without physical column names. No index was invented for them.", "");
for (const table of prepared) for (const item of table.unresolvedUniques ?? []) coverage.push(`- \`${table.table}\`: ${item}`);
fs.writeFileSync(path.join(docs, "v32-coverage.md"), coverage.join("\n") + "\n");

const matrix = ["# Foreign-key decision matrix", "", "Date: 20 November 2026. Default: project-owner-approved `ON DELETE NO ACTION` where the v3.2 dictionary does not state a delete action. Explicit cascade text overrides the default. A review flag does not change the action.", "", "| FK | Target | Documented action | Effective action | Review | Reason |", "|---|---|---|---|---|---|"];
for (const fk of manifest.foreignKeys) matrix.push(`| \`${fk.id}\` | \`${fk.target}.${fk.targetColumn}\` | ${fk.documented ?? "Not stated"} | ${fk.effective} | ${fk.review} | ${fk.reason} |`);
for (const table of blocked) for (const column of table.columns.filter((item) => item.fkDecl)) matrix.push(`| \`${table.table}.${column.name}\` | \`${column.fkDecl.table}.${column.fkDecl.column}\` | ${column.cascade ? "CASCADE" : "Not stated"} | Not configured | BLOCKED_PGVECTOR | The owning table is not in the EF model because \`vector(1536)\` cannot be mapped without pgvector. |`);
fs.writeFileSync(path.join(docs, "fk-decision-matrix.md"), matrix.join("\n") + "\n");

const proposal = ["# Migration proposal manifest", "", "No migration file was generated. The snapshot still describes the B0/B1 chain. The runtime model is intentionally ahead of that snapshot.", "", "Running `dotnet ef migrations add` against the current model would put all 87 unmapped-in-snapshot tables into one migration. Review should instead approve the slices below. Generation of each slice needs a separate authorization and a model that contains only that slice plus the already migrated tables.", "", "| Batch | Tables | Migration state | Proposed name |", "|---|---|---|---|"];
const migrationNames = { B0: "InitialIdentityOrganisationProject", B1: "AddIdentityAuthenticationFoundation", B2: "AddPortfolioItemsAndServiceCategories", B3: "AddStaffAndSavedContractors", B4: "AddProjectAccessAndHistory", B5: "AddTenderQuotationsAndAgreements", B6: "AddExecutionTasksAndInspections", B7: "AddWorkforceAndDailyEvidence", B8: "AddProcurementAndReceipts", B9: "AddCommercialDocumentsAndHandover", B10: "AddClaimsPaymentsAndAdjustments", B11: "AddAdministrationFilesAndAudit", B12: "AddAiJobOutputs", B13: "AddAiDocumentChunks", B14: "AddOptionalModelLineage" };
for (const batch of ["B0", "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B9", "B10", "B11", "B12", "B13", "B14"]) {
  const tables = prepared.filter((table) => batchOf.get(table.id) === batch);
  const state = batch === "B0" || batch === "B1" ? "Generated and previously applied on the disposable database" : batch === "B13" ? "Blocked by pgvector" : "Proposal only";
  proposal.push(`| ${batch} | ${tables.length} | ${state} | \`${migrationNames[batch]}\` |`);
}
proposal.push("", "Destructive risk: none of the proposed slices alter B0 or B1 tables. They add tables, keys, indexes, and checks. Do not apply them to `buildzync_dev` or `buildzync_migration_test`.", "", "Circular inserts stay valid with `NO ACTION`: create the nullable side first, then set the back-reference. Required cycles are not present. The required/optional pairs are `users.organisation_id` (optional) with `organisations.owner_pm_user_id` (required), `quotations.tender_invitation_id` (required) with `tender_invitations.submitted_quotation_id` (optional), and `decision_options.decision_item_id` (required) with `owner_decision_items.selected_option_id` (optional). Self-references `quotations.supersedes_quotation_id`, `project_tasks.rectification_subtask_id`, and `contract_adjustment_entries.reverses_entry_id` are optional.", "");
fs.writeFileSync(path.join(docs, "migration-proposal.md"), proposal.join("\n") + "\n");

const blockers = ["# Schema blocker register", "", "Updated 20 November 2026 after the approved `NO ACTION` default. A missing delete action is no longer a blocker.", "", "| Item | Status | Why it remains open |", "|---|---|---|", "| `company_ai_doc_chunks` | BLOCKED_PGVECTOR | `embedding vector(1536)` needs pgvector. It is not installed and was not created. |", "| `contractor_reviews` ratings | Mapped optional | The dictionary gives `CHECK (rating BETWEEN 1 AND 5)` and does not say `NOT NULL`. Nullability was not invented as required. |", "| `tender_invitation_documents` uniqueness | Index not created | The note says `UNIQUE(invite,file)` and does not name `tender_invitation_id` and `project_attachment_id`. |", "| `purchase_order_lines` uniqueness | Index not created | The note says `UNIQUE(PO,item_code)` and does not name `purchase_order_id`. |", "| `daily_site_reports` alias | Resolved by section 7.2 | The alias `UNIQUE(project,date,supervisor,version_no)` is also stated with physical column names. That physical unique index is mapped. |", "| Tax, rounding, retention, legal evidence, activation | OPEN_POLICY | Storage columns are mapped. No status transition, tax rule, or purge behavior was added. |", "| Dev2 feature behavior | Not this task | Dev2 still owns Active-to-Handover and Admin API behavior. This run mapped persistence only. |", ""];
fs.writeFileSync(path.join(docs, "schema-blockers.md"), blockers.join("\n") + "\n");
fs.mkdirSync(path.join(docs, "decisions"), { recursive: true });
fs.writeFileSync(path.join(docs, "decisions", "2026-11-20-fk-delete-default.md"), `# FK delete default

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
