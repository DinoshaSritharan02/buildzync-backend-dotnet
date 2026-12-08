namespace BuildZync.Application.Identity.Onboarding;

public sealed record EmailDeliverabilityResult(bool IsDeliverable, string? ErrorMessage = null)
{
    public static EmailDeliverabilityResult Valid() => new(true, null);

    public static EmailDeliverabilityResult Invalid(string message) => new(false, message);
}

/// <summary>
/// Validates whether a registration email address can actually receive mail
/// (domain MX/syntax rules, disposable domain blocklist, optional verification API).
/// </summary>
public interface IEmailDeliverabilityValidator
{
    Task<EmailDeliverabilityResult> ValidateAsync(
        string normalizedEmail,
        CancellationToken cancellationToken = default);
}
