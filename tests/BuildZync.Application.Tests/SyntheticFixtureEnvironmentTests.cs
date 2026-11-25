using BuildZync.Application.TestSupport;
using BuildZync.Application.Abstractions;
using BuildZync.Application.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace BuildZync.Application.Tests;

public class SyntheticFixtureEnvironmentTests
{
    [Theory]
    [InlineData("Production", false)]
    [InlineData("Development", false)]
    [InlineData("Testing", false)]
    [InlineData("Staging", false)]
    public void Normal_composition_does_not_register_an_active_project_fake(string environment, bool enabled)
    {
        var services = new ServiceCollection();
        services.AddDev2ActiveAndAdminSkeletons();
        services.AddDev2SyntheticActiveFixtures(new StubHostEnvironment { EnvironmentName = environment }, enabled);
        using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetService<IActiveProjectReadClient>());
        Assert.DoesNotContain(services, d => d.ImplementationType == typeof(FakeActiveProjectReadClient));
    }

    [Fact]
    public void Production_composition_rejects_the_flag_before_registering_a_fake()
    {
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() => services.AddDev2SyntheticActiveFixtures(
            new StubHostEnvironment { EnvironmentName = Environments.Production }, true));
        Assert.Empty(services);
    }

    [Fact]
    public void Explicit_development_composition_resolves_the_existing_port()
    {
        var services = new ServiceCollection();
        services.AddDev2SyntheticActiveFixtures(new StubHostEnvironment { EnvironmentName = Environments.Development }, true);
        using var provider = services.BuildServiceProvider();
        Assert.IsType<FakeActiveProjectReadClient>(provider.GetRequiredService<IActiveProjectReadClient>());
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Testing", true)]
    [InlineData("Staging", false)]
    [InlineData("Production", false)]
    public void Fixture_flag_is_effective_only_in_development_or_testing(string name, bool expected)
    {
        var env = new StubHostEnvironment { EnvironmentName = name };
        Assert.Equal(expected, SyntheticFixtureEnvironment.IsAllowed(env, true));
        var services = new ServiceCollection();
        if (expected)
        {
            services.AddDev2SyntheticActiveFixtures(env, true);
            Assert.Contains(services, d => d.ServiceType == typeof(IActiveProjectReadClient));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => services.AddDev2SyntheticActiveFixtures(env, true));
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(IActiveProjectReadClient));
        }
    }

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
