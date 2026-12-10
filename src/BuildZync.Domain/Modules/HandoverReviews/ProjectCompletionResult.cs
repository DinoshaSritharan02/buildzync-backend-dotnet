using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.HandoverReviews;

public sealed record ProjectCompletionResult(
    ProjectLifecycleStatus LifecycleStatus,
    DigitalHandover FinalHandoverPackage,
    HandoverEvent CompletionEvent,
    ProjectCompletionAuditEvent Audit);
