namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Owner-prefixed Active Project routes currently live in Shared feature endpoint classes
/// (claims, documents, handover, payment-proof, quality, tasks, variations) and are tagged
/// <c>ActiveProject-Owner</c> in OpenAPI. Split into Owner/* files only when a feature is Owner-only.
/// </summary>
internal static class ActiveProjectOwnerFolderMarker
{
}
