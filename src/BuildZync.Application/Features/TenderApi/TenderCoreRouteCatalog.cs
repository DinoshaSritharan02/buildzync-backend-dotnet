namespace BuildZync.Application.Features.TenderApi;

/// <summary>
/// Register-checked M2 core operations. Published stays false until sign-off.
/// </summary>
public static class TenderCoreRouteCatalog
{
    public const string ApprovalPending = "PENDING";

    public const string ApprovedUnpublished = "APPROVED_UNPUBLISHED";

    public const string RegisterProvisional = "documented_untyped_detail_review";

    public const string RegisterApproved = "approved_limited_2026-11-26";

    public static IReadOnlyList<TenderRouteContract> Operations { get; } =
    [
        Route("POST", "/v1/owner/projects", "OWNER", "OwnerDraftApplicationService.CreateAsync", approved: true),
        Route("GET", "/v1/owner/projects/{projectId}", "OWNER", "OwnerDraftApplicationService.ReadAsync", approved: true),
        Route("PATCH", "/v1/owner/projects/{projectId}", "OWNER", "OwnerDraftApplicationService.EditAsync", approved: true),
        Route("GET", "/v1/public/contractors", "PUBLIC", "PrivateInvitationApplicationService.SearchDirectoryAsync", approved: true),
        Route("POST", "/v1/owner/projects/{projectId}/tenders", "OWNER", "PrivateInvitationApplicationService.IssueAsync", approved: false),
        Route("GET", "/v1/owner/projects/{projectId}/tenders", "OWNER", "PrivateInvitationApplicationService.ReadForOwnerAsync", approved: false),
        Route("GET", "/v1/owner/projects/{projectId}/tenders/{tenderId}/quotes", "OWNER", "OwnerQuoteComparisonService.CompareAsync", approved: false),
        Route("GET", "/v1/owner/projects/{projectId}/tenders/{tenderId}/bids-comparison", "OWNER", "OwnerQuoteComparisonService.CompareAsync", approved: true),
        Route("GET", "/v1/owner/quotations/{quotationId}", "OWNER", "OwnerQuoteComparisonService.ReadSubmittedAsync", approved: false),
        Route("GET", "/v1/contractor/tenders", "CONTRACTOR_PM", "PrivateInvitationApplicationService.ListOwnAsync", approved: false),
        Route("GET", "/v1/contractor/tenders/{tenderId}", "CONTRACTOR_PM", "PrivateInvitationApplicationService.ReadOwnAsync", approved: false),
        Route("POST", "/v1/contractor/tenders/{tenderId}/decline", "CONTRACTOR_PM", "PrivateInvitationApplicationService.RespondAsync", approved: true),
        Route("POST", "/v1/contractor/tenders/{tenderId}/quotes", "CONTRACTOR_PM", "QuotationApplicationService.CreateAsync", approved: false),
        Route("PATCH", "/v1/contractor/quotations/{quotationId}", "CONTRACTOR_PM", "QuotationApplicationService.ReplaceDraftAsync", approved: false),
        Route("POST", "/v1/contractor/quotations/{quotationId}/submit", "CONTRACTOR_PM", "QuotationApplicationService.SubmitAsync", approved: false),
        Route("POST", "/v1/contractor/quotations/{quotationId}/revisions", "CONTRACTOR_PM", "QuotationApplicationService.ReviseAsync", approved: false),
        Route("GET", "/v1/quotations/{quotationId}/boq-lines", "AUTHENTICATED_SCOPED", "QuotationApplicationService.ReadAsync", approved: false),
        Route("POST", "/v1/contractor/tenders/{tenderId}/accept", "CONTRACTOR_PM", "PrivateInvitationApplicationService.RespondAsync", approved: true)
    ];

    public static TenderRouteContract AcceptProposal =>
        Operations.Single(operation => operation.Path.EndsWith("/accept", StringComparison.Ordinal));

    private static TenderRouteContract Route(string method, string path, string actor, string? service, bool approved) =>
        new(
            method,
            path,
            actor,
            service,
            Published: false,
            Approval: approved ? ApprovedUnpublished : ApprovalPending,
            RegisterStatus: approved ? RegisterApproved : RegisterProvisional);
}

public sealed record TenderRouteContract(
    string Method,
    string Path,
    string Actor,
    string? ApplicationService,
    bool Published,
    string Approval,
    string RegisterStatus);
