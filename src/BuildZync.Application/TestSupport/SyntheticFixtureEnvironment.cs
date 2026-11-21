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
        if (environment.IsProduction() && enableSyntheticFixtures)
        {
            throw new InvalidOperationException(
                "Synthetic Active Project fixtures cannot be enabled in Production.");
        }
    }

    public static bool IsAllowed(IHostEnvironment environment, bool enableSyntheticFixtures) =>
        !environment.IsProduction() && enableSyntheticFixtures;
}
