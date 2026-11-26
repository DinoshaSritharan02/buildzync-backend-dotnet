using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Abstractions;

/// <summary>Admin governance directory + registry + announcements (Testing fixtures / adapters).</summary>
public interface IAdminGovernanceWorkspace
{
    Task<IReadOnlyList<PlatformUserAccount>> ListUsersAsync(CancellationToken cancellationToken = default);

    Task<PlatformUserAccount?> GetUserAsync(Guid userId, CancellationToken cancellationToken = default);

    void SaveUser(PlatformUserAccount account);

    Task<IReadOnlyList<PlatformOrganisationAccount>> ListOrganisationsAsync(
        CancellationToken cancellationToken = default);

    Task<PlatformOrganisationAccount?> GetOrganisationAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default);

    void SaveOrganisation(PlatformOrganisationAccount organisation);

    Task<IReadOnlyList<AdminProjectRegistryRecord>> ListProjectsAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlatformAnnouncement>> ListAnnouncementsAsync(
        CancellationToken cancellationToken = default);

    Task<PlatformAnnouncement?> GetAnnouncementAsync(
        Guid announcementId,
        CancellationToken cancellationToken = default);

    void SaveAnnouncement(PlatformAnnouncement announcement);

    Task<IReadOnlyList<AnnouncementDeliveryAttempt>> ListDeliveryAttemptsAsync(
        Guid announcementId,
        CancellationToken cancellationToken = default);

    void SaveDeliveryAttempt(AnnouncementDeliveryAttempt attempt);

    Task<IReadOnlyList<AdminOperationalSetting>> ListSettingsAsync(
        CancellationToken cancellationToken = default);

    Task<AdminOperationalSetting?> GetSettingByKeyAsync(
        string settingKey,
        CancellationToken cancellationToken = default);

    void SaveSetting(AdminOperationalSetting setting);

    Task<IReadOnlyList<AdminAuditEvent>> ListAuditAsync(
        Guid? subjectId = null,
        AdminAuditCategory? category = null,
        CancellationToken cancellationToken = default);

    void AppendAudit(AdminAuditEvent auditEvent);

    int PendingVerificationCases { get; }

    string ReportingPeriod { get; }
}
