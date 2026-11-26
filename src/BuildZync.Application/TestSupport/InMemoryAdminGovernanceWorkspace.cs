using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local Admin governance workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryAdminGovernanceWorkspace : IAdminGovernanceWorkspace
{
    private readonly ConcurrentDictionary<Guid, PlatformUserAccount> _users;
    private readonly ConcurrentDictionary<Guid, PlatformOrganisationAccount> _organisations;
    private readonly ConcurrentDictionary<Guid, AdminProjectRegistryRecord> _projects;
    private readonly ConcurrentDictionary<Guid, PlatformAnnouncement> _announcements;
    private readonly ConcurrentDictionary<Guid, AnnouncementDeliveryAttempt> _deliveries = new();
    private readonly ConcurrentDictionary<Guid, AdminOperationalSetting> _settings;
    private readonly ConcurrentDictionary<Guid, AdminAuditEvent> _audits = new();

    public InMemoryAdminGovernanceWorkspace()
        : this(
            SyntheticAdminFixture.SeedUsers,
            SyntheticAdminFixture.SeedOrganisations,
            SyntheticAdminFixture.SeedProjects,
            SyntheticAdminFixture.SeedAnnouncements,
            SyntheticAdminFixture.SeedSettings)
    {
    }

    public InMemoryAdminGovernanceWorkspace(
        IEnumerable<PlatformUserAccount> users,
        IEnumerable<PlatformOrganisationAccount> organisations,
        IEnumerable<AdminProjectRegistryRecord> projects,
        IEnumerable<PlatformAnnouncement> announcements,
        IEnumerable<AdminOperationalSetting> settings)
    {
        _users = new ConcurrentDictionary<Guid, PlatformUserAccount>(
            users.ToDictionary(u => u.UserId));
        _organisations = new ConcurrentDictionary<Guid, PlatformOrganisationAccount>(
            organisations.ToDictionary(o => o.OrganisationId));
        _projects = new ConcurrentDictionary<Guid, AdminProjectRegistryRecord>(
            projects.ToDictionary(p => p.ProjectId));
        _announcements = new ConcurrentDictionary<Guid, PlatformAnnouncement>(
            announcements.ToDictionary(a => a.Id));
        _settings = new ConcurrentDictionary<Guid, AdminOperationalSetting>(
            settings.ToDictionary(s => s.Id));
    }

    public int PendingVerificationCases => SyntheticAdminFixture.PendingVerificationCases;

    public string ReportingPeriod => SyntheticAdminFixture.ReportingPeriod;

    public Task<IReadOnlyList<PlatformUserAccount>> ListUsersAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PlatformUserAccount> list = _users.Values
            .OrderBy(u => u.CreatedAt)
            .ThenBy(u => u.UserId)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<PlatformUserAccount?> GetUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _users.TryGetValue(userId, out var user);
        return Task.FromResult(user);
    }

    public void SaveUser(PlatformUserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        _users[account.UserId] = account;
    }

    public Task<IReadOnlyList<PlatformOrganisationAccount>> ListOrganisationsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PlatformOrganisationAccount> list = _organisations.Values
            .OrderBy(o => o.DisplayName)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<PlatformOrganisationAccount?> GetOrganisationAsync(
        Guid organisationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _organisations.TryGetValue(organisationId, out var org);
        return Task.FromResult(org);
    }

    public void SaveOrganisation(PlatformOrganisationAccount organisation)
    {
        ArgumentNullException.ThrowIfNull(organisation);
        _organisations[organisation.OrganisationId] = organisation;
    }

    public Task<IReadOnlyList<AdminProjectRegistryRecord>> ListProjectsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AdminProjectRegistryRecord> list = _projects.Values.ToList();
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<PlatformAnnouncement>> ListAnnouncementsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PlatformAnnouncement> list = _announcements.Values
            .OrderByDescending(a => a.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<PlatformAnnouncement?> GetAnnouncementAsync(
        Guid announcementId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _announcements.TryGetValue(announcementId, out var announcement);
        return Task.FromResult(announcement);
    }

    public void SaveAnnouncement(PlatformAnnouncement announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        _announcements[announcement.Id] = announcement;
    }

    public Task<IReadOnlyList<AnnouncementDeliveryAttempt>> ListDeliveryAttemptsAsync(
        Guid announcementId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AnnouncementDeliveryAttempt> list = _deliveries.Values
            .Where(a => a.AnnouncementId == announcementId)
            .ToList();
        return Task.FromResult(list);
    }

    public void SaveDeliveryAttempt(AnnouncementDeliveryAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        _deliveries[attempt.Id] = attempt;
    }

    public Task<IReadOnlyList<AdminOperationalSetting>> ListSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AdminOperationalSetting> list = _settings.Values
            .OrderBy(s => s.SettingKey)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<AdminOperationalSetting?> GetSettingByKeyAsync(
        string settingKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var match = _settings.Values.FirstOrDefault(s =>
            string.Equals(s.SettingKey, settingKey, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match);
    }

    public void SaveSetting(AdminOperationalSetting setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        _settings[setting.Id] = setting;
    }

    public Task<IReadOnlyList<AdminAuditEvent>> ListAuditAsync(
        Guid? subjectId = null,
        AdminAuditCategory? category = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AdminAuditEvent> list = _audits.Values
            .Where(e => subjectId is null || e.SubjectId == subjectId)
            .Where(e => category is null || e.Category == category)
            .OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.Id)
            .ToList();
        return Task.FromResult(list);
    }

    public void AppendAudit(AdminAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        _audits[auditEvent.Id] = auditEvent;
    }
}
