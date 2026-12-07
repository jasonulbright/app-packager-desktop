using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Pages;
using ApplicationPackagerUI.Views.Windows;
using System.Windows;
using Wpf.Ui.DependencyInjection;

namespace ApplicationPackagerUI;

public partial class App : Application
{
    private IHost? _host;

    public static IServiceProvider Services =>
        ((App)Current)._host!.Services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Helpers.LayoutRounding.Register();
        Helpers.OpaqueWindowSurface.Register();
        Helpers.TextSmoothing.Register();
        Helpers.StillMenus.Register();

        DispatcherUnhandledException += (_, args) =>
        {
            // The app log of the running app, or one of its own when the error came before the services.
            var log = _host?.Services.GetService<ApplicationPackagerEngine.Services.Logging.IAppLog>()
                ?? new ApplicationPackagerEngine.Services.Logging.AppLog();
            System.Windows.MessageBox.Show(
                Helpers.UnhandledError.Report(args.Exception, log),
                "App Packager Desktop",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            args.Handled = true;
        };

        // The per-site layout starts before any store is read: migration of the single-site data (copy, verify, keep the old files), then the active site.
        // The copy and the wait for another process that copies run off the UI thread.
        try { await Task.Run(() => ApplicationPackagerEngine.Services.SiteStartup.Initialize()); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The single-site layout stays in use.
            ApplicationPackagerEngine.Services.SiteContext.Deactivate();
        }

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices((context, services) =>
            {
                services.AddNavigationViewPageProvider();

                services.AddSingleton<INavigationService, NavigationService>();
                services.AddSingleton<ISnackbarService, SnackbarService>();
                services.AddSingleton<IContentDialogService, ContentDialogService>();

                services.AddPackagerServices();
                services.AddSidebar();
                services.AddSingleton<IWorkbenchBuildLauncher, WorkbenchBuildLauncher>();
                services.AddSingleton<PublishDialogs>();
                services.AddSingleton<IPublishDialogs>(sp => sp.GetRequiredService<PublishDialogs>());
                services.AddSingleton<IWsusPrompts>(sp => sp.GetRequiredService<PublishDialogs>());
                services.AddSingleton<IDiscoveryPrompt, DiscoveryPrompt>();
                services.AddSingleton<ApplicationPackagerEngine.Services.Update.UpdateService>();
                services.AddSingleton<UpdateCoordinator>();
                services.AddSingleton<IChangePlanDialogs, ChangePlanDialogs>();

                services.AddSingleton<SiteManager>();
                services.AddSingleton(sp =>
                {
                    var settings = sp.GetRequiredService<SettingsService>();
                    var sites = sp.GetRequiredService<SiteManager>();
                    return new SiteStateService(settings.Load, ApplicationPackagerEngine.Services.ConfigMgrConsole.IsInstalled,
                        refresh => settings.OperatorSaved += _ => refresh(), refresh => sites.Changed += refresh);
                });
                // Tests the ConfigMgr connection again from the status of the strip, in the background after a failure, and when the window is
                // activated or the network returns (Q-223). The test is the one of the Packages page, so every page shows the same result.
                services.AddSingleton(sp => new ConfigMgrReconnector(sp.GetRequiredService<SiteStateService>(),
                    ConfigMgrReconnector.ThroughDispatcher(() => System.Windows.Application.Current?.Dispatcher,
                        background => sp.GetRequiredService<PackagesViewModel>().TestConnectionFromStripAsync(background)),
                    log: message => sp.GetRequiredService<PackagesViewModel>().AppendLog(message),
                    takeOver: ConfigMgrReconnector.ThroughDispatcher(() => System.Windows.Application.Current?.Dispatcher,
                        () => sp.GetRequiredService<PackagesViewModel>().TakeOverConnectionTestFromStripAsync())));
                services.AddSingleton<ContextStripViewModel>();
                services.AddTransient<AddSiteWindow>();
                services.AddTransient<ApplicationPackagerUI.ViewModels.Windows.AddSiteViewModel>();
                services.AddSingleton<MainWindow>();
                services.AddSingleton<MainWindowViewModel>();

                // Setup window: transient so a re-open starts from the stored settings.
                services.AddTransient<SetupWindow>();
                services.AddTransient<SetupWindowViewModel>();

                // Workbench window: transient so every open starts from the stored profiles.
                services.AddTransient<WorkbenchWindow>();
                services.AddTransient<WorkbenchWindowViewModel>();

                services.AddSingleton<PackagesPage>();
                services.AddSingleton<PackagesViewModel>();
                services.AddSingleton<CatalogViewModel>();
                services.AddTransient<CatalogWindow>();
                services.AddTransient<ConvertFromCmViewModel>(sp => new ConvertFromCmViewModel(
                    sp.GetRequiredService<ApplicationPackagerEngine.Services.CmImport.ICmImportRunner>(),
                    System.IO.Path.Combine(sp.GetRequiredService<SettingsService>().Load().DownloadRoot, "CmImport"),
                    () => sp.GetRequiredService<IntuneDeploymentService>().LoadPublishOptions()));
                services.AddTransient<ConvertFromCmWindow>();
                services.AddSingleton<SettingsPage>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<IPublishActionHost>(sp => sp.GetRequiredService<PackagesViewModel>());
                services.AddSingleton<ISettingsReload>(sp => sp.GetRequiredService<SettingsViewModel>());
                services.AddAddFlows();
                services.AddDetectionTesterPage();
                services.AddMaintenanceWindowsPage();
                services.AddCollectionCompliancePage();
                services.AddInstallerAnalysisPage();
                services.AddDeploymentHelperPage();
                services.AddDpContentManagerPage();
                services.AddPivotsScriptsPage();
                services.AddSiteHygienePage();

                // The tool pages that hold data of a site are built from their registrations, once for each site.
                var registrations = services.ToList();
                services.AddSingleton(sp => new SitePages(sp, registrations));

                services.AddHostedService<ApplicationHostService>();
            })
            .Build();

        await _host.StartAsync();
    }

    /// <summary>The longest wait at exit for the hosted services to stop.</summary>
    private static readonly TimeSpan ExitStopTimeout = TimeSpan.FromSeconds(10);

    // An async OnExit returns at its first await and the process can end before the stop runs.
    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);

        AppShutdown.Complete(_host, ExitStopTimeout, () => Environment.Exit(e.ApplicationExitCode));
    }
}
