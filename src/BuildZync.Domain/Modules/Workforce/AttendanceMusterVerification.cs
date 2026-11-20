namespace BuildZync.Domain.Modules.Workforce;

public class AttendanceMusterVerification
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public DateOnly Date { get; set; }

    public string ShiftType { get; set; } = "Day";

    public required string SupervisorUserId { get; set; }

    public string? MusterPhotoUrl { get; set; }

    public int WorkerCountPresent { get; set; }

    public decimal GeoLatitude { get; set; }

    public decimal GeoLongitude { get; set; }

    public string? VerifiedByPmUserId { get; set; }

    public string VerificationStatus { get; set; } = "Pending";

    public bool PhotoPurgedAfterVerification { get; set; } = false;

    public DateTimeOffset? VerifiedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string StorageDeleteStatus { get; set; } = "NotRequested";

    public DateTimeOffset? StorageDeletedAt { get; set; }

    public string? MusterFileAssetId { get; set; }
}
