using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.AddFlow;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-223 review 9, F3: the Packages page and the reconnector take ONE log throttle from the container, as the app composes them, and neither
/// can be built without one. A test that injects a shared throttle cannot hide a production wiring that builds two.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ConfigMgrConnectionRegistrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apd-pkgconn-reg-" + Guid.NewGuid().ToString("N"));
    private readonly string? _saved = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);

    public ConfigMgrConnectionRegistrationTests() => Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _saved);
        TestCleanup.DeleteDirectory(_root);
    }

    // The composition of the app for the page and the connection: what App.xaml.cs registers, with the services of the window shell that the page needs.
    private static ServiceProvider Compose()
    {
        var services = new ServiceCollection().AddPackagerServices().AddAddFlows().AddConfigMgrConnection();
        services.AddSingleton<Wpf.Ui.INavigationService, Wpf.Ui.NavigationService>();
        services.AddSingleton<Wpf.Ui.ISnackbarService, Wpf.Ui.SnackbarService>();
        services.AddSingleton<Wpf.Ui.IContentDialogService, Wpf.Ui.ContentDialogService>();
        services.AddSingleton<IChangePlanDialogs, ChangePlanDialogs>();
        services.AddSingleton<PublishDialogs>();
        services.AddSingleton<IPublishDialogs>(sp => sp.GetRequiredService<PublishDialogs>());
        services.AddSingleton<IDiscoveryPrompt, DiscoveryPrompt>();
        services.AddSingleton<PackagesViewModel>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void ThePageAndTheReconnectorGetTheSameThrottleFromTheContainer()
    {
        StaTestHelper.Run(() =>
        {
            using var provider = Compose();

            var throttle = provider.GetRequiredService<FailureLogThrottle>();
            var page = provider.GetRequiredService<PackagesViewModel>();
            var reconnector = provider.GetRequiredService<ConfigMgrReconnector>();

            Assert.Same(throttle, page.FailureLogThrottle);
            Assert.Same(throttle, typeof(ConfigMgrReconnector).GetField("_logThrottle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(reconnector));
        });
    }

    [Fact]
    public void ThereIsOneRegistrationOfTheThrottleAndItIsASingleton()
    {
        var services = new ServiceCollection().AddPackagerServices().AddAddFlows().AddConfigMgrConnection();

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(FailureLogThrottle));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ConfigMgrReconnector) && d.Lifetime != ServiceLifetime.Singleton);
        Assert.Single(services, d => d.ServiceType == typeof(ConfigMgrReconnector));
    }

    [Fact]
    public void TheThrottleOfTheContainerResetsWhenTheSharedStateBecomesConnected()
    {
        using var provider = Compose();
        var throttle = provider.GetRequiredService<FailureLogThrottle>();
        var state = provider.GetRequiredService<SiteStateService>();
        var key = FailureKey.Of(state.Current.SiteCode, state.Current.Host, "ERROR:SITE_DRIVE_FAILED", null);

        Assert.True(throttle.ShouldWrite(key));
        Assert.False(throttle.ShouldWrite(key));
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Connected);

        Assert.True(throttle.ShouldWrite(key));
    }

    [Fact]
    public void NeitherTheReconnectorNorThePageCanBeBuiltWithoutAThrottle()
    {
        var reconnector = typeof(ConfigMgrReconnector).GetConstructors().Single();
        var fromReconnector = Assert.Single(reconnector.GetParameters(), p => p.ParameterType == typeof(FailureLogThrottle));
        Assert.False(fromReconnector.IsOptional);
        Assert.False(fromReconnector.HasDefaultValue);

        var page = typeof(PackagesViewModel).GetConstructors().Single();
        var fromPage = Assert.Single(page.GetParameters(), p => p.ParameterType == typeof(FailureLogThrottle));
        Assert.False(fromPage.IsOptional);
        Assert.False(fromPage.HasDefaultValue);

        Assert.Throws<ArgumentNullException>(() => new ConfigMgrReconnector(new SiteStateService(() => new AppSettings(), () => true), null!, _ => Task.CompletedTask));
    }

    [Fact]
    public void OnlyTheRegistrationBuildsAThrottleOrAReconnectorInTheApp()
    {
        // App.xaml.cs and every other file of the app take them from the container; a second construction would be a second throttle.
        var src = Path.Combine(ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot(), "src");
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => Path.GetFileName(f) is not "ConfigMgrConnectionRegistration.cs")
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("new FailureLogThrottle(", StringComparison.Ordinal) || text.Contains("new ConfigMgrReconnector(", StringComparison.Ordinal);
            })
            .Select(Path.GetFileName)
            .ToList();
        Assert.Empty(offenders);
        Assert.Contains("services.AddConfigMgrConnection();", File.ReadAllText(Path.Combine(src, "ApplicationPackagerUI", "App.xaml.cs")));
    }
}
