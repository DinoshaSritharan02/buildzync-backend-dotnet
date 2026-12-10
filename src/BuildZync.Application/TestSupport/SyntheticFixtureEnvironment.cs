using Microsoft.Extensions.Hosting;

namespace BuildZync.Application.TestSupport;

/// <summary>
/// Guards synthetic fixtures so they cannot be enabled as a production Auth/ACTIVE bypass.
/// </summary>
public static class SyntheticFixtureEnvironment
{
    public const string EnableConfigKey = "BuildZync:EnableSyntheticFixtures";

    public static void EnsureAllowed(IHostEnvironment environment, bool enableSyntheticFixtures)
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing") && enableSyntheticFixtures)
        {
            throw new InvalidOperationException(
                "Synthetic Active Project fixtures require Development or Testing.");
        }
    }

    public static bool IsAllowed(IHostEnvironment environment, bool enableSyntheticFixtures) =>
        (environment.IsDevelopment() || environment.IsEnvironment("Testing")) && enableSyntheticFixtures;
}
