namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Complete a Pending upload intent with a private object key (not a public URL).</summary>
public sealed record MediaCompleteUploadRequest(
    Guid IntentId,
    string ObjectKey,
    string Sha256,
    string AccessClass = "SupervisorInternal");
