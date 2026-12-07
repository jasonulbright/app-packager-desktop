using Microsoft.Extensions.DependencyInjection;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// The services of the ConfigMgr connection status (Q-223), registered in one place so the app and a test build the same composition. There is ONE
/// <see cref="FailureLogThrottle"/>: the Packages page and the reconnector both take it from here, so a failure that the page logged is the same failure
/// for the reconnector, and the site that answers resets the failures for both.
/// </summary>
public static class ConfigMgrConnectionRegistration
{
    /// <summary>
    /// Registers the site manager, the shared state, the one log throttle (which resets on the state) and the reconnector. The reconnector takes the throttle
    /// from the container: its constructor has no default for it.
    /// </summary>
    public static IServiceCollection AddConfigMgrConnection(this IServiceCollection services)
    {
        services.AddSingleton<SiteManager>();
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<SettingsService>();
            var sites = sp.GetRequiredService<SiteManager>();
            return new SiteStateService(settings.Load, ApplicationPackagerEngine.Services.ConfigMgrConsole.IsInstalled,
                refresh => settings.OperatorSaved += _ => refresh(), refresh => sites.Changed += refresh);
        });
        // The state tells the throttle when the site answers, whichever route set the state to Connected.
        services.AddSingleton(sp => new FailureLogThrottle(sp.GetRequiredService<SiteStateService>()));
        // Tests the ConfigMgr connection again from the status of the strip, in the background after a failure, and when the window is
        // activated or the network returns (Q-223). The test is the one of the Packages page, so every page shows the same result.
        services.AddSingleton(sp => new ConfigMgrReconnector(sp.GetRequiredService<SiteStateService>(), sp.GetRequiredService<FailureLogThrottle>(),
            ConfigMgrReconnector.ThroughDispatcher(() => System.Windows.Application.Current?.Dispatcher,
                background => sp.GetRequiredService<ViewModels.Pages.PackagesViewModel>().TestConnectionFromStripAsync(background)),
            log: message => sp.GetRequiredService<ViewModels.Pages.PackagesViewModel>().AppendLog(message),
            takeOver: ConfigMgrReconnector.ThroughDispatcher(() => System.Windows.Application.Current?.Dispatcher,
                () => sp.GetRequiredService<ViewModels.Pages.PackagesViewModel>().TakeOverConnectionTestFromStripAsync())));
        return services;
    }
}
