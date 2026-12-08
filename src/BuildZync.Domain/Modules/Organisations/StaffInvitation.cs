using System.Text.Json;

namespace BuildZync.Domain.Modules.Organisations;

public class StaffInvitation
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string InvitedByUserId { get; set; }

    public required string Email { get; set; }

    public required string Phone { get; set; }

    public required string Role { get; set; }

    public required string FullName { get; set; }

    public required string Status { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }

    public string? AcceptedUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public required string InviteTokenHash { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? AvatarUrl { get; set; }

    public string AssignedProjectIdsJson { get; set; } = "[]";

    public static IReadOnlyList<string> ParseAssignedProjectIds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<string>();
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(json);
            return parsed is null
                ? Array.Empty<string>()
                : parsed
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => id.Trim())
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    public static string SerializeAssignedProjectIds(IEnumerable<string>? projectIds)
    {
        if (projectIds is null)
        {
            return "[]";
        }

        var normalized = projectIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return JsonSerializer.Serialize(normalized);
    }
}
