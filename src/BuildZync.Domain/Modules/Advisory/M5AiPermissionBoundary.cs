namespace BuildZync.Domain.Modules.Advisory;

/// <summary>
/// Fail-closed boundary for M5 AI 09/10/11. This does not implement those use cases
/// and does not configure a provider.
/// </summary>
public static class M5AiFeatures
{
    public const string VoiceDailyLogDraft = "ai-09-voice-daily-log-draft";

    public const string ChatFormalization = "ai-10-chat-formalization";

    public const string VisualMilestonePrecheck = "ai-11-visual-milestone-precheck";
}

public static class M5AiPermissionBoundary
{
    public const bool ProductionProviderConfigured = false;

    public const bool AutoSubmitApproved = false;

    public const bool AutoPublishApproved = false;

    public const bool AutoMessageApproved = false;

    public const bool AutoMilestoneApprovalApproved = false;

    public static bool MayInvokeProvider(string featureCode)
    {
        _ = featureCode;
        return ProductionProviderConfigured;
    }

    public static M5AiBoundaryDecision Evaluate(string featureCode) =>
        new(
            featureCode,
            ProviderState: "unconfigured",
            MayInvokeProvider: false,
            MaySubmitDailyLog: AutoSubmitApproved,
            MayPublishEvidence: AutoPublishApproved,
            MaySendMessage: AutoMessageApproved,
            MayApproveMilestone: AutoMilestoneApprovalApproved,
            HumanReviewRequired: true,
            SourceKeptDistinctFromOutput: true);
}

public sealed record M5AiBoundaryDecision(
    string FeatureCode,
    string ProviderState,
    bool MayInvokeProvider,
    bool MaySubmitDailyLog,
    bool MayPublishEvidence,
    bool MaySendMessage,
    bool MayApproveMilestone,
    bool HumanReviewRequired,
    bool SourceKeptDistinctFromOutput);
