# Schema Proposal — Persistent Media Upload Intents & Composite Tenant FKs (`M5-14` / `BZSTD-83`)

```metadata
request-id: PROP-M5-14-MEDIA-UPLOAD-INTENTS-20261129
status: APPLIED
approval: APPROVED (DEC-M5-14-SCHEMA-2026-11-30)
application: APPLIED (Migration 20261130083011_AddM5MediaUploadIntentsM6FinanceAndUniqueConstraints)
proposer: Dev1 (in coordination with Dev2 FieldOperations)
reviewer: Dev1
module: FieldOperations / Media
rationale: Separate pre-upload intent rows (currently stored in file_assets with 'intent://' synthetic keys) into a dedicated table with composite tenant FKs on task_evidence and file_assets.
affected-tables: media_upload_intents (new), file_assets, task_evidence, task_defect_events, quality_inspections
field-mapping: media_upload_intents(id varchar(64) PK, project_id varchar(64) FK->projects, org_id varchar(64) nullable FK->organisations, task_id varchar(64) nullable FK->project_tasks, uploaded_by_user_id varchar(64) FK->users, intended_mime_type varchar(120), intended_size_bytes bigint CHECK(>0 AND <=15728640), status varchar(32), attempt_count integer CHECK(>=1), completed_file_asset_id varchar(64) nullable FK->file_assets, created_at timestamptz); composite FK task_evidence(project_id, task_id) -> project_tasks(project_id, id) & (project_id, file_asset_id) -> file_assets(project_id, id)
api-impact: Preserves /v1/files/upload-sessions*, /v1/files/{assetId}/complete, /v1/files/{assetId}/download-grants contracts; removes synthetic 'intent://' sentinel rows from file_assets
compatibility: Requires backfill or cleanup of any existing 'Intent:%' rows in file_assets before activating non-null object_key format CHECK constraints
rollout: Approve retention/bucket policy -> Dev1 generates ordered migration creating media_upload_intents and tightening file_assets CHECKs -> migrate EfEvidenceMediaWorkspace
rollback: Reverse table creation after draining active Pending upload sessions
tenant-impact: Composite (project_id, id) FKs eliminate cross-project task_evidence / file_asset association at DB layer
security-impact: Enforces namespace CHECK (object_key NOT LIKE 'http%' AND object_key NOT LIKE 'intent://%'), private storage ACL, and malware-scan state column addition if approved
tests: EvidenceMediaServiceTests + UnconfiguredObjectStorageProvider tests verify offline behavior; live PG SQLSTATE tests await migration approval
migration-order: Independent of B13; after migration 19 (M3)
```

## Pending Operational & Policy Decisions
1. **Object Storage Bucket & KMS Policy**: Exact private bucket name, cloud provider SDK, signed upload/download TTL (`300s` proposed), and IAM credentials.
2. **Malware Scanning Gate**: Confirm whether `file_assets` requires a `scan_status` column (`PendingScan | Clean | Quarantined`) prior to allowing download grants or AI Vault indexing.
3. **Media Retention Policy**: Deletion/archive retention window for raw site photos (`daily_site_reports`, `attendance_muster_verifications`, `ai_voice_transcripts.audio_retention_until`).
