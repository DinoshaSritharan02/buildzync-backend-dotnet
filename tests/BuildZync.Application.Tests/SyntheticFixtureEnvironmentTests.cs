using BuildZync.Application.TestSupport;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace BuildZync.Application.Tests;

public class SyntheticFixtureEnvironmentTests
{
    [Fact]
    public void Production_Cannot_Enable_Synthetic_Fixtures()
    {
        var env = new StubHostEnvironment { EnvironmentName = Environments.Production };

        Assert.Throws<InvalidOperationException>(() =>
            SyntheticFixtureEnvironment.EnsureAllowed(env, enableSyntheticFixtures: true));
    }

    [Fact]
    public void Development_Can_Enable_Synthetic_Fixtures()
    {
        var env = new StubHostEnvironment { EnvironmentName = Environments.Development };

        SyntheticFixtureEnvironment.EnsureAllowed(env, enableSyntheticFixtures: true);
        Assert.True(SyntheticFixtureEnvironment.IsAllowed(env, true));
        Assert.False(SyntheticFixtureEnvironment.IsAllowed(env, false));
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "BuildZync.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
