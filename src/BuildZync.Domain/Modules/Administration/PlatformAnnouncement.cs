namespace BuildZync.Domain.Modules.Administration;

public class PlatformAnnouncement
{
    public required string Id { get; set; }

    public required string Title { get; set; }

    public required string Message { get; set; }

    public required string TargetRoles { get; set; }

    public string Priority { get; set; } = "Standard";

    public string BannerColor { get; set; } = "Orange";

    public bool IsActive { get; set; } = true;

    public DateTimeOffset ValidFrom { get; set; }

    public DateTimeOffset ValidUntil { get; set; }

    public required string CreatedByAdminId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
