# Schema Proposal — `company_ai_doc_chunks` (`B13` / `M0-03` / `M2-12`)

```metadata
request-id: PROP-B13-AI-DOC-CHUNKS-20261129
status: APPLIED
approval: APPROVED (PO/Dev2 2026-12-01; vector(1536) verified via gemini-embedding-001)
application: APPLIED (Migration 21: 20261130201221_AddB13CompanyAiDocChunks)
proposer: Dev1 (coordination with Dev2 Active/Vault)
reviewer: Dev1
module: Advisory / CompanyAiVault
rationale: Support pgvector-backed company knowledge chunk storage and tenant-filtered RAG similarity retrieval once PG18 pgvector binaries and embedding dimensions are approved.
affected-tables: company_ai_doc_chunks (new T47)
field-mapping: id varchar(64), doc_id varchar(64) FK->company_ai_knowledge_docs(id) CASCADE, vault_id varchar(64) FK->company_ai_vaults(id) NO ACTION, org_id varchar(64) FK->organisations(id) NO ACTION, chunk_index integer, chunk_text text, token_count integer, embedding vector(1536), metadata jsonb, created_at timestamptz, embedding_model varchar(100)
api-impact: Internal retrieval only via IVaultChunkRetriever; no public vector leakage
compatibility: Additive table once Pgvector.EntityFrameworkCore package and vector extension are enabled; no breaking change to 99 existing tables
rollout: Install PG18 pgvector binary -> CREATE EXTENSION vector -> add Pgvector.EntityFrameworkCore -> Dev1 generates ordered migration 20
rollback: Drop company_ai_doc_chunks via coordinated Down migration or pre-deploy snapshot restore
tenant-impact: Mandatory WHERE org_id = @orgId AND vault_id = @vaultId pre-filter before any HNSW similarity ordering; composite index (org_id, doc_id)
security-impact: Prevents cross-organisation prompt/rate leakage; requires embedding_model + dimension consistency guard
tests: Offline InMemoryVaultChunkStore / StoreBackedVaultChunkRetriever tests pass; live B13/pgvector tests remain NOT_RUN until extension approved
migration-order: After migration 19 (20261126164701_AddM3ActivationOutboxAndConfirmationState) and after B12/B14 unique index cleanup if bundled
```

## Proposed C# Entity & EF Configuration (NOT ADDED TO `BuildZyncDbContext`)

```csharp
public class CompanyAiDocChunk
{
    public required string Id { get; set; }
    public required string DocId { get; set; }
    public required string VaultId { get; set; }
    public required string OrgId { get; set; }
    public int ChunkIndex { get; set; }
    public required string ChunkText { get; set; }
    public int TokenCount { get; set; }
    // Requires Pgvector.Vector / float[] mapped to pgvector `vector(1536)` once approved
    public float[] Embedding { get; set; } = [];
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public required string EmbeddingModel { get; set; }
}
```

### Blocking Approvals
1. Product Owner + Ops approval for `vector(1536)` dimension and embedding model (`text-embedding-3-small` vs `text-embedding-004`).
2. PG 18.7 `vector.dll` / `vector.control` installation verified by `scripts/check-pgvector.ps1` returning `PASS_VECTOR_ENABLED`.
3. `hasVector` HNSW index operator class confirmation (`vector_cosine_ops`) before Dev1 generates migration `20`.
