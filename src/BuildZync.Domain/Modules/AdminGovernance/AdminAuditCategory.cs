namespace BuildZync.Domain.Modules.AdminGovernance;

public enum AdminAuditCategory
{
    AnnouncementPublish = 0,
    AnnouncementModerate = 1,
    AnnouncementDeliveryRetry = 2,
    AnnouncementValidate = 3,
    AnnouncementConfigure = 4,
    SettingsCreate = 5,
    SettingsUpdate = 6,
    SettingsDeactivate = 7,
    AccountSuspend = 8,
    AccountReactivate = 9,
    OrganisationSuspend = 10,
    OrganisationReactivate = 11
}
