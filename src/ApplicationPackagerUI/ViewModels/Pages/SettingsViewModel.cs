using System.Diagnostics;
using System.IO;
using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using Wpf.Ui.Appearance;

namespace ApplicationPackagerUI.ViewModels.Pages;

public partial class SettingsViewModel : ObservableObject, ISettingsReload
{
    private readonly SettingsService _settingsService;
    private readonly PackagerPreferencesService _prefsSync;
    private readonly ISnackbarService _snackbarService;
    private readonly PackagesViewModel _packagesViewModel;
    private readonly PackagerDiscoveryService _discoveryService;

    public ObservableCollection<InstallParameterGroup> InstallParameterGroups { get; } = [];
    [ObservableProperty] private bool _skipConfigReview;
    [ObservableProperty] private string _installParameterSummary = "";

    [ObservableProperty] private string _companyName = "";

    [ObservableProperty] private string _siteCode = "MCM";
    [ObservableProperty] private string _providerMachine = "";
    partial void OnProviderMachineChanged(string value) => Discovery.ProviderMachine = value ?? "";
    [ObservableProperty] private string _fileShareRoot = AppSettings.ExampleShare;
    [ObservableProperty] private string _downloadRoot = @"C:\temp\ap";
    [ObservableProperty] private string _packagersRoot = "";
    [ObservableProperty] private bool _checkForUpdatesAtStartup = true;
    [ObservableProperty] private bool _showPackIcons = true;
    [ObservableProperty] private bool _useWindowsProxy = true;

    [ObservableProperty] private double? _estimatedRuntimeMins = 15;
    [ObservableProperty] private double? _maximumRuntimeMins = 30;
    [ObservableProperty] private string _contentFallback = DeploymentTypeContentOptions.Allow;
    [ObservableProperty] private string _slowNetworkDeploymentMode = DeploymentTypeContentOptions.Download;

    /// <summary>The global application title defaults.</summary>
    public ApplicationTitleOptions TitleOptions { get; } = new();

    /// <summary>The Script Signing section; written to the store only by Save Settings.</summary>
    public ScriptSigningEditor Signing { get; } = new();

    /// <summary>The Discover unmanaged software fields; written to the store only by Save Settings.</summary>
    public DiscoverySettingsEditor Discovery { get; } = new();

    /// <summary>Settings, Discover not selected: scans the products that the Catalog hides and that were not dismissed (the commands of the App Packager page).</summary>
    public IAsyncRelayCommand DiscoverNotSelectedCommand => _packagesViewModel.DiscoverCommand;

    /// <summary>Settings, Discover all: scans every product.</summary>
    public IAsyncRelayCommand DiscoverAllCommand => _packagesViewModel.DiscoverAllCommand;

    /// <summary>The tips of the two Discover buttons: the cause while they are off, otherwise what they do.</summary>
    public string DiscoverNotSelectedToolTip => _packagesViewModel.DiscoverNotSelectedToolTip;
    public string DiscoverAllToolTip => _packagesViewModel.DiscoverAllToolTip;

    /// <summary>Why the two Discover buttons are off, or what they do.</summary>
    public string DiscoverToolTip => _packagesViewModel.DiscoverToolTip;

    /// <summary>Settings, Test connection: connects with the values on the page, shown under the buttons.</summary>
    [RelayCommand]
    private async Task TestDiscoveryConnection()
    {
        var basis = _settingsService.Load();
        basis.SiteCode = SiteCode;
        basis.ProviderMachine = ProviderMachine;
        await _packagesViewModel.TestDiscoveryConnectionAsync(Discovery.Snapshot(basis));
    }

    /// <summary>What the last Discover run reported, or the error it ended with. Shown under the two buttons.</summary>
    public string DiscoverStatus => _packagesViewModel.DiscoverStatus;

    /// <summary>The Sidebar section; it applies each change at once and is not part of Save Settings.</summary>
    public SidebarSettingsEditor Sidebar { get; }

    [ObservableProperty] private string _m365Channel = "MonthlyEnterprise";

    // Per-app: Citrix Workspace switches. The controls bind into this object;
    // an indeterminate box or an empty choice is "not set".
    [ObservableProperty] private CitrixWorkspaceSwitches _cwaSwitches = CompleteSwitches(null);
    [ObservableProperty] private string _cwaPreview = "";

    // Local installer folders and side files, one row per definition or key
    public ObservableCollection<PathSettingRow> LocalSourceRows { get; } = [];
    public ObservableCollection<PathSettingRow> SideFileRows { get; } = [];

    // Systems in Use: a publish button whose system is not in use stays disabled.
    [ObservableProperty] private bool _useConfigMgr = true;
    [ObservableProperty] private bool _useIntune;
    [ObservableProperty] private bool _useWsus;

    /// <summary>The WSUS Publishing section; written to the store only by Save Settings.</summary>
    public WsusPublishingEditor Wsus { get; }

    [ObservableProperty] private string _intuneTenantId = "";
    [ObservableProperty] private string _intuneClientId = "";
    [ObservableProperty] private string _intuneCloud = ApplicationPackagerEngine.Services.IntuneCloudEnvironment.Commercial;
    public IReadOnlyList<string> IntuneCloudChoices { get; } = ApplicationPackagerEngine.Services.IntuneCloudEnvironment.DisplayChoices;
    [ObservableProperty] private string _intuneMinimumWindowsRelease = ApplicationPackagerEngine.Services.IntuneWindowsReleases.Default;

    // Version rule and supersedence mode: the site defaults. Shipped: Minimum, Minimum, Off.
    public IReadOnlyList<string> VersionRuleChoices { get; } = ["Minimum", "Exact"];
    public IReadOnlyList<string> SupersedenceModeChoices { get; } = ["Off", "Replace", "Replace and uninstall"];
    [ObservableProperty] private string _configMgrVersionRule = "Minimum";
    [ObservableProperty] private string _intuneVersionRule = "Minimum";
    [ObservableProperty] private string _supersedenceMode = "Off";
    /// <summary>The releases the page offers, and the stored one when the list does not know it, so that the box shows what is published.</summary>
    [ObservableProperty] private IReadOnlyList<string> _intuneWindowsReleaseChoices = ApplicationPackagerEngine.Services.IntuneWindowsReleases.Known;

    /// <summary>
    /// Secret entry only. Never loaded from settings and never persisted in this form: an empty
    /// box on save keeps the stored secret, a typed value replaces it DPAPI-protected.
    /// </summary>
    [ObservableProperty] private string _intuneClientSecret = "";

    [ObservableProperty] private bool _hasStoredIntuneSecret;

    /// <summary>
    /// Key entry only. Never loaded from settings: an empty box on save keeps the stored
    /// key, a typed value replaces it DPAPI-protected.
    /// </summary>
    [ObservableProperty] private string _nvdApiKey = "";
    [ObservableProperty] private string _gitHubToken = "";
    [ObservableProperty] private bool _hasStoredGitHubToken;
    [ObservableProperty] private bool _removeGitHubToken;
    [ObservableProperty] private string? _gitHubEffectiveSource;
    public string GitHubTokenHint => GitHubApiStatusService.TokenBoxHint(HasStoredGitHubToken, GitHubEffectiveSource);
    public string GitHubTokenNote => GitHubApiStatusService.TokenBoxNote(HasStoredGitHubToken, GitHubEffectiveSource);
    partial void OnHasStoredGitHubTokenChanged(bool value) { OnPropertyChanged(nameof(GitHubTokenHint)); OnPropertyChanged(nameof(GitHubTokenNote)); }
    partial void OnGitHubEffectiveSourceChanged(string? value) { OnPropertyChanged(nameof(GitHubTokenHint)); OnPropertyChanged(nameof(GitHubTokenNote)); }
    [ObservableProperty] private bool _hasStoredNvdApiKey;
    [ObservableProperty] private bool _removeNvdApiKey;
    [ObservableProperty] private bool _lookupCvesAfterCheckMecm;

    public string NvdApiKeyHint => HasStoredNvdApiKey ? "Stored — leave empty to keep it" : "Not set";

    partial void OnHasStoredNvdApiKeyChanged(bool value) => OnPropertyChanged(nameof(NvdApiKeyHint));

    [ObservableProperty] private string _iconPackStatus = "";
    [ObservableProperty] private bool _iconPackBusy;

    public bool IconPackIdle => !IconPackBusy;

    partial void OnIconPackBusyChanged(bool value) => OnPropertyChanged(nameof(IconPackIdle));

    [ObservableProperty] private string _gitHubApiStatus = "Checking...";
    [ObservableProperty] private bool _gitHubApiBusy;

    public bool GitHubApiIdle => !GitHubApiBusy;

    partial void OnGitHubApiBusyChanged(bool value) => OnPropertyChanged(nameof(GitHubApiIdle));

    [ObservableProperty] private ApplicationTheme _currentTheme = ApplicationTheme.Dark;

    [ObservableProperty] private string _contentLayout = ContentLayouts.Nested;
    [ObservableProperty] private bool _autoDistribute;
    [ObservableProperty] private string _dpGroupName = "";
    [ObservableProperty] private bool _deployToTestCollection;
    [ObservableProperty] private string _testCollectionName = "";
    [ObservableProperty] private bool _testCollectionIsUser;
    [ObservableProperty] private bool _createTestCollectionIfMissing;
    [ObservableProperty] private bool _verifyShareContent;

    /// <summary>The test deployment needs distributed content, so its fields follow the auto-distribute switch.</summary>
    public bool TestDeploymentAvailable => AutoDistribute;
    partial void OnAutoDistributeChanged(bool value) => OnPropertyChanged(nameof(TestDeploymentAvailable));

    [ObservableProperty] private string _oneClickAction = OneClickActions.Report;
    [ObservableProperty] private bool _oneClickForce;
    [ObservableProperty] private double? _oneClickCadenceDays = 7;
    [ObservableProperty] private bool _oneClickDefaultConfigMgr = true;
    [ObservableProperty] private bool _oneClickDefaultWsus;
    [ObservableProperty] private bool _oneClickDefaultIntune;
    /// <summary>Skip or Overwrite.</summary>
    [ObservableProperty] private string _oneClickOnExisting = ApplicationPackagerEngine.Services.OneClick.OneClickOnExisting.Skip;

    /// <summary>The per-application destinations of applications the grid does not list; a save keeps them.</summary>
    private Dictionary<string, DestinationSet> _unlistedDestinations = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The supersedence grid: every application of the App Packager page with its own mode, or "Follow the default".</summary>
    public ObservableCollection<SupersedenceRow> SupersedenceRows { get; } = [];

    /// <summary>The choices of a grid row.</summary>
    public IReadOnlyList<string> SupersedenceRowChoices => ApplicationPackagerEngine.Services.Supersedence.SupersedenceGrid.Choices;

    /// <summary>The copy of the supersedence settings that the grid edits; Save Settings writes it.</summary>
    private ApplicationPackagerEngine.Services.Supersedence.SupersedenceSettings _supersedenceWork = new();

    /// <summary>The working copies that the columns of the grid edit; Save Settings writes what changed.</summary>
    private readonly ApplicationWork _work = new();
    private bool _cellsRefreshing;
    private readonly Dictionary<string, GridProfileFields.State> _profileCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The columns of the registry (one registration for each per-application setting).</summary>
    public IReadOnlyList<ApplicationColumn> ApplicationColumnList => ApplicationColumns.All;

    /// <summary>The ids of the columns that the grid shows.</summary>
    public HashSet<string> VisibleColumnIds { get; }

    /// <summary>The columns that a bulk action can set.</summary>
    public IReadOnlyList<string> BulkColumns => ApplicationColumns.All.Select(c => c.Header).ToList();

    [ObservableProperty] private string _bulkColumn = "Supersedence";
    [ObservableProperty] private string _bulkValue = "Off";

    /// <summary>The scope of a bulk action: Selected applications, Filtered applications (those the search box shows) or All applications.</summary>
    public IReadOnlyList<string> BulkScopes { get; } = ["Selected applications", "Filtered applications", "All applications"];

    [ObservableProperty] private string _bulkScope = "Selected applications";

    /// <summary>The text of the search box: the grid shows the applications whose name or vendor contains it.</summary>
    [ObservableProperty] private string _applicationFilter = "";

    /// <summary>The values of the column that the bulk action sets; empty for a text column.</summary>
    public IReadOnlyList<string> BulkValues => ApplicationColumns.All.FirstOrDefault(c => c.Header == BulkColumn)?.Choices ?? [];

    partial void OnBulkColumnChanged(string value)
    {
        OnPropertyChanged(nameof(BulkValues));
        BulkValue = ApplicationColumns.All.FirstOrDefault(c => c.Header == value)?.ResetValue ?? "";
    }

    /// <summary>True when the row passes the search box.</summary>
    public bool MatchesFilter(SupersedenceRow row) =>
        string.IsNullOrWhiteSpace(ApplicationFilter)
        || row.Application.Contains(ApplicationFilter.Trim(), StringComparison.OrdinalIgnoreCase)
        || row.Vendor.Contains(ApplicationFilter.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Tells the page to apply the search box to the grid view.</summary>
    public event Action? FilterChanged;

    partial void OnApplicationFilterChanged(string value) => FilterChanged?.Invoke();

    public int SupersedenceSelectedCount => SupersedenceRows.Count(r => r.IsSelected);

    public ObservableCollection<OneClickRow> OneClickRows { get; } = [];
    public int OneClickTrackedCount => OneClickRows.Count(r => r.Tracked);
    /// <summary>Size of the application list the grid mirrors.</summary>
    public int PackagerCount => _packagesViewModel.Packagers.Count;

    [ObservableProperty] private string _consoleStatus = "";
    [ObservableProperty] private string _sevenZipStatus = "";
    [ObservableProperty] private string _contentPrepStatus = "";
    [ObservableProperty] private bool _contentPrepBusy;
    public bool ContentPrepIdle => !ContentPrepBusy;
    partial void OnContentPrepBusyChanged(bool value) => OnPropertyChanged(nameof(ContentPrepIdle));

    public string AppVersion { get; } = ReadAppVersion();

    /// <summary>The folder that holds the settings, which APP_PACKAGER_DATA_ROOT moves.</summary>
    public string SettingsFolder { get; } = ReadSettingsFolder();

    private static string ReadSettingsFolder()
    {
        try { return AppDataPaths.Root; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPackager");
        }
    }

    public string IntuneSecretHint => HasStoredIntuneSecret
        ? "Stored — leave empty to keep it"
        : "Not set";

    partial void OnHasStoredIntuneSecretChanged(bool value) => OnPropertyChanged(nameof(IntuneSecretHint));

    private readonly SiteManager? _siteManager;
    private readonly Func<Task<GitHubApiStatus>> _gitHubQuery;

    /// <summary>Tells the App Packager page that the saved systems may have changed. A test replaces it.</summary>
    public Action RefreshPublishState { get; set; }

    public SettingsViewModel(SettingsService settingsService, PackagerPreferencesService prefsSync, ISnackbarService snackbarService,
        PackagesViewModel packagesViewModel, PackagerDiscoveryService discoveryService,
        ApplicationPackagerEngine.Services.Wsus.IWsusAdminClient wsusClient, IWsusPrompts wsusPrompts, SidebarService sidebarService,
        SiteManager? siteManager = null,
        SiteStateService? siteState = null,
        Func<Task<GitHubApiStatus>>? gitHubQuery = null)
    {
        _siteManager = siteManager;
        _siteState = siteState;
        _gitHubQuery = gitHubQuery ?? (() => GitHubApiStatusService.QueryAsync());
        RefreshPublishState = () => packagesViewModel.RefreshPublishActionState();
        _settingsService = settingsService;
        Sidebar = new SidebarSettingsEditor(sidebarService);
        _prefsSync = prefsSync;
        _snackbarService = snackbarService;
        _packagesViewModel = packagesViewModel;
        _packagesViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PackagesViewModel.DiscoverStatus)) OnPropertyChanged(nameof(DiscoverStatus));
            if (e.PropertyName is nameof(PackagesViewModel.DiscoverNotSelectedToolTip) or nameof(PackagesViewModel.DiscoverAllToolTip))
                OnPropertyChanged(e.PropertyName);
        };
        _discoveryService = discoveryService;
        Wsus = new WsusPublishingEditor(wsusClient, prompts: wsusPrompts);

        VisibleColumnIds = ApplicationColumns.VisibleIds(settingsService.Load().ApplicationSettingsColumns);
        TrackEditors();
        TrackSiteState();

        prefsSync.MigrateFromPs1IfNeeded();
        LoadSettings();
        RefreshIconPackStatus();
        RefreshToolStatus();
        _ = RefreshGitHubApiStatusAsync();
        _ = LoadInstallParameterGroupsAsync();
    }

    /// <summary>
    /// One group per definition that declares install parameters, each starting from
    /// the saved values so the panels show what the next stage will use.
    /// </summary>
    private async Task LoadInstallParameterGroupsAsync()
    {
        var saved = _settingsService.Load().InstallerSettingValues;
        var definitions = await _discoveryService.LoadDefinitionsAsync();
        InstallParameterGroups.Clear();
        foreach (var def in definitions.Where(d => d.InstallerSettings is { Length: > 0 })
                                       .OrderBy(d => d.Application, StringComparer.OrdinalIgnoreCase))
        {
            var values = saved.TryGetValue(def.Id, out var stored)
                ? new Dictionary<string, string>(stored)
                : new Dictionary<string, string>();
            InstallParameterGroups.Add(new InstallParameterGroup
            {
                DefinitionId = def.Id,
                Application = def.Application,
                Vendor = def.Vendor,
                Parameters = def.InstallerSettings!,
                Values = values
            });
        }
        InstallParameterSummary = InstallParameterGroups.Count == 0
            ? "No definition declares install parameters."
            : $"{InstallParameterGroups.Count} applications carry install parameters.";

        LoadPathRows(definitions);
        AdoptSection(InstallPrefix);
        AdoptSection(PathPrefix);
    }

    /// <summary>Puts the saved install parameters back. A new group object makes its panel show the saved values again.</summary>
    private void ReloadInstallParameters(AppSettings stored)
    {
        for (var i = 0; i < InstallParameterGroups.Count; i++)
        {
            var group = InstallParameterGroups[i];
            InstallParameterGroups[i] = new InstallParameterGroup
            {
                DefinitionId = group.DefinitionId,
                Application = group.Application,
                Vendor = group.Vendor,
                Parameters = group.Parameters,
                Values = stored.InstallerSettingValues.TryGetValue(group.DefinitionId, out var values) ? new Dictionary<string, string>(values) : new()
            };
        }
    }

    /// <summary>The line under a Local Installer Sources row: the mode, the file name rule and what to put in the folder.</summary>
    public static string LocalSourceRowHint(LocalSourceConfig source)
    {
        var line = source.IsRequired
            ? $"Required. Stage takes the newest {source.Filter} from this folder."
            : $"Optional. With a folder set, Stage takes the newest {source.Filter} from it instead of downloading.";
        if (source.VersionFromFile) line += " The version comes from the file; there is no web version source.";
        if (!source.RequireSignature) line += " An unsigned file is staged, and the log says so.";
        return string.IsNullOrWhiteSpace(source.Note) ? line : line + " " + source.Note.Trim();
    }

    /// <summary>
    /// One folder row per definition with a local installer source and one
    /// file row per side-file key, each starting from the saved path.
    /// </summary>
    private void LoadPathRows(IReadOnlyList<AppDefinition> definitions)
    {
        var s = _settingsService.Load();
        LocalSourceRows.Clear();
        foreach (var def in definitions.Where(d => d.LocalSource is not null)
                                       .OrderBy(d => d.Application, StringComparer.OrdinalIgnoreCase))
        {
            LocalSourceRows.Add(Tracked(new PathSettingRow
            {
                Key = def.Id,
                Label = def.Application,
                Hint = LocalSourceRowHint(def.LocalSource!),
                IsFolder = true,
                Path = s.LocalSourceFolders.TryGetValue(def.Id, out var folder) ? folder : ""
            }));
        }

        SideFileRows.Clear();
        foreach (var group in definitions.SelectMany(d => (d.SideFiles ?? []).Select(f => (Definition: d, File: f)))
                                         .GroupBy(x => x.File.Key, StringComparer.OrdinalIgnoreCase)
                                         .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var first = group.First();
            SideFileRows.Add(Tracked(new PathSettingRow
            {
                Key = first.File.Key,
                Label = $"{string.Join(", ", group.Select(x => x.Definition.Application).Distinct())} - {first.File.Label}",
                Hint = $"Copied beside the installer as {first.File.FileName}. Stage refuses to run without it.",
                FileFilter = $"{first.File.FileName}|{first.File.FileName}|All files (*.*)|*.*",
                Path = s.SideFiles.TryGetValue(first.File.Key, out var file) ? file : ""
            }));
        }
    }

    private PathSettingRow Tracked(PathSettingRow row)
    {
        row.PropertyChanged += (_, _) => RefreshDirtyState();
        return row;
    }

    private static void SetOrRemove(Dictionary<string, string> map, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) map.Remove(key);
        else map[key] = value.Trim();
    }

    /// <summary>A copy with every section present and empty strings for unset choices, so the controls can bind.</summary>
    private static CitrixWorkspaceSwitches CompleteSwitches(CitrixWorkspaceSwitches? source)
    {
        var copy = source is null
            ? new CitrixWorkspaceSwitches()
            : System.Text.Json.JsonSerializer.Deserialize<CitrixWorkspaceSwitches>(
                System.Text.Json.JsonSerializer.Serialize(source))!;
        copy.Store ??= new CwaStore();
        copy.Installation ??= new CwaInstallation();
        copy.Plugins ??= new CwaPlugins();
        copy.UpdateAndTelemetry ??= new CwaUpdateAndTelemetry();
        copy.StorePolicy ??= new CwaStorePolicy();
        copy.Components ??= new CwaComponents();
        copy.Hdx ??= new CwaHdx();
        copy.Installation.ClientName ??= "";
        copy.UpdateAndTelemetry.AutoUpdateStream ??= "";
        copy.UpdateAndTelemetry.AURolloutPriority ??= "";
        copy.Hdx.DisableSetting ??= "";
        copy.Store.Name ??= "";
        copy.Store.Url ??= "";
        copy.UpdateAndTelemetry.AutoUpdateCheck ??= "";
        copy.StorePolicy.AllowAddStore ??= "";
        copy.StorePolicy.AllowSavePwd ??= "";
        return copy;
    }

    /// <summary>The stored form: empty strings become null, which the builder and the PS1 packagers read as not set.</summary>
    private static CitrixWorkspaceSwitches TrimSwitches(CitrixWorkspaceSwitches edited)
    {
        var copy = CompleteSwitches(edited);
        static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        copy.Store!.Name = Text(copy.Store.Name);
        copy.Store.Url = Text(copy.Store.Url);
        copy.UpdateAndTelemetry!.AutoUpdateCheck = Text(copy.UpdateAndTelemetry.AutoUpdateCheck);
        copy.StorePolicy!.AllowAddStore = Text(copy.StorePolicy.AllowAddStore);
        copy.StorePolicy.AllowSavePwd = Text(copy.StorePolicy.AllowSavePwd);
        copy.Installation!.ClientName = Text(copy.Installation.ClientName);
        copy.UpdateAndTelemetry.AutoUpdateStream = Text(copy.UpdateAndTelemetry.AutoUpdateStream);
        copy.UpdateAndTelemetry.AURolloutPriority = Text(copy.UpdateAndTelemetry.AURolloutPriority);
        copy.Hdx!.DisableSetting = Text(copy.Hdx.DisableSetting);
        return copy;
    }

    /// <summary>Shows the Current and LTSR command lines the current choices produce, with each skipped setting.</summary>
    [RelayCommand]
    private void PreviewCwa()
    {
        var switches = TrimSwitches(CwaSwitches);
        var lines = new List<string>();
        foreach (var stream in new[] { CitrixInstallArguments.Current, CitrixInstallArguments.Ltsr })
        {
            var built = CitrixInstallArguments.Build(switches, stream);
            lines.Add($"{stream}: {string.Join(" ", built.Arguments)}");
            lines.AddRange(built.Warnings.Select(w => $"  {stream} warning: {w}"));
        }
        CwaPreview = string.Join(Environment.NewLine, lines);
    }

    private void RefreshIconPackStatus() =>
        IconPackStatus = IconPackService.StatusText(
            IconPackService.ReadStatus(IconPackService.UserDefinitionsDirectory()));

    private static string ReadAppVersion()
    {
        var assembly = Assembly.GetEntryAssembly();
        var informational = assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        // The informational version carries the pre-release suffix; the build stamps a source hash after '+'.
        if (!string.IsNullOrWhiteSpace(informational))
            return informational.Split('+')[0];
        return assembly?.GetName().Version?.ToString(3) ?? "unknown";
    }

    /// <summary>
    /// Presence of the three external tools the flows shell out to: the Configuration
    /// Manager console module, 7-Zip, and the Win32 Content Prep Tool. Read once when the
    /// page opens; the prep tool row refreshes after a download.
    /// </summary>
    private void RefreshToolStatus()
    {
        var adminUi = Environment.GetEnvironmentVariable("SMS_ADMIN_UI_PATH");
        var module = string.IsNullOrWhiteSpace(adminUi) ? null : Path.GetFullPath(Path.Combine(adminUi, "..", "ConfigurationManager.psd1"));
        ConsoleStatus = module is not null && File.Exists(module)
            ? $"Found: {module}"
            : "Not found. Install the Configuration Manager console; ConfigMgr packaging runs its PowerShell module.";

        var sevenZip = ArchiveExtractionService.FindSevenZip();
        SevenZipStatus = sevenZip is not null
            ? $"Found: {sevenZip}"
            : "Not found. Install 7-Zip; installer analysis and archive extraction need 7z.exe.";

        var prep = IntuneDeploymentService.InstalledToolPath();
        ContentPrepStatus = prep is not null
            ? $"Found: {prep}"
            : "Not downloaded yet. Fetched on first Intune build, or download it now.";
    }

    /// <summary>Downloads the Win32 Content Prep Tool ahead of the first Intune build.</summary>
    [RelayCommand]
    private async Task DownloadContentPrepAsync()
    {
        if (ContentPrepBusy) return;
        ContentPrepBusy = true;
        try
        {
            var path = await IntuneDeploymentService.DownloadToolAsync();
            ContentPrepStatus = $"Found: {path}";
            _snackbarService.Show("Content Prep Tool", "IntuneWinAppUtil.exe downloaded and verified.",
                Wpf.Ui.Controls.ControlAppearance.Success, new SymbolIcon(SymbolRegular.Checkmark24), TimeSpan.FromSeconds(4));
        }
        catch (Exception ex)
        {
            ContentPrepStatus = $"Download failed: {ex.Message}";
            _snackbarService.Show("Content Prep Tool", ex.Message,
                Wpf.Ui.Controls.ControlAppearance.Caution, new SymbolIcon(SymbolRegular.Warning24), TimeSpan.FromSeconds(6));
        }
        finally
        {
            ContentPrepBusy = false;
        }
    }

    [RelayCommand]
    private void OpenReleases()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/jasonulbright/app-packager-desktop/releases") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _snackbarService.Show("Releases", ex.Message,
                Wpf.Ui.Controls.ControlAppearance.Caution, new SymbolIcon(SymbolRegular.Warning24), TimeSpan.FromSeconds(4));
        }
    }

    /// <summary>
    /// Asks api.github.com for the quota of the credentials the scrapers use.
    /// The query is the only network call on this page and runs when it opens,
    /// so a sweep about to hit the anonymous budget is visible beforehand.
    /// </summary>
    [RelayCommand]
    private async Task RefreshGitHubApiStatusAsync()
    {
        // A refresh that is asked for while one runs (a token saved while the first query is out) runs once more after it.
        if (GitHubApiBusy) { _gitHubRefreshQueued = true; return; }
        GitHubApiBusy = true;
        try
        {
            do
            {
                _gitHubRefreshQueued = false;
                // The token is read before the first await of the query, and reading it can start the gh CLI: not on the UI thread.
                var status = await Task.Run(_gitHubQuery);
                GitHubApiStatus = status.StatusText();
                GitHubEffectiveSource = status.Source;
            }
            while (_gitHubRefreshQueued);
        }
        finally
        {
            GitHubApiBusy = false;
        }
    }

    private bool _gitHubRefreshQueued;
    private SystemsInUse? _loadedSystems;

    /// <summary>
    /// Downloads and installs the packager icon pack. The service reports every failure
    /// as a message, so the button surfaces an outcome rather than an error dialog.
    /// </summary>
    [RelayCommand]
    private async Task DownloadIconPackAsync()
    {
        IconPackBusy = true;
        try
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString();
            var result = await new IconPackService().InstallAsync(
                IconPackService.UserDefinitionsDirectory(), version,
                definitionSourceDirectories: [
                    IconPackService.UserDefinitionsDirectory(),
                    IconPackService.BundledDefinitionsDirectory()
                ]);

            RefreshIconPackStatus();
            // The Packages grid shows the icons of the pack: it reads them again after an update, without a restart.
            if (result.Installed) Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<PackagesViewModel>(App.Services)?.RefreshIcons();

            _snackbarService.Show(
                "Icon pack", result.Message,
                result.Installed ? Wpf.Ui.Controls.ControlAppearance.Success : Wpf.Ui.Controls.ControlAppearance.Caution,
                new SymbolIcon(result.Installed ? SymbolRegular.Checkmark24 : SymbolRegular.Warning24),
                TimeSpan.FromSeconds(6));
        }
        finally
        {
            IconPackBusy = false;
        }
    }

    /// <summary>
    /// Installs the icon pack from a local or UNC zip, for hosts whose proxy blocks the
    /// release download. Same outcome-as-message handling as the download button.
    /// </summary>
    [RelayCommand]
    private async Task InstallIconPackFromFileAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select icon pack zip",
            Filter = "Icon pack (*.zip)|*.zip",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;

        IconPackBusy = true;
        try
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString();
            var result = await new IconPackService().InstallFromFileAsync(
                dialog.FileName, IconPackService.UserDefinitionsDirectory(), version,
                definitionSourceDirectories: [
                    IconPackService.UserDefinitionsDirectory(),
                    IconPackService.BundledDefinitionsDirectory()
                ]);

            RefreshIconPackStatus();
            // The Packages grid shows the icons of the pack: it reads them again after an update, without a restart.
            if (result.Installed) Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<PackagesViewModel>(App.Services)?.RefreshIcons();

            _snackbarService.Show(
                "Icon pack", result.Message,
                result.Installed ? Wpf.Ui.Controls.ControlAppearance.Success : Wpf.Ui.Controls.ControlAppearance.Caution,
                new SymbolIcon(result.Installed ? SymbolRegular.Checkmark24 : SymbolRegular.Warning24),
                TimeSpan.FromSeconds(6));
        }
        finally
        {
            IconPackBusy = false;
        }
    }

    /// <summary>Discards every unsaved edit on the page by reading the store again.</summary>
    [RelayCommand]
    private void DiscardChanges()
    {
        var shown = CurrentTheme;
        LoadSettings();
        // The theme choice shows at once, so a discard also brings back the saved theme.
        if (CurrentTheme != shown) ThemeApplier.Apply(CurrentTheme);
    }

    /// <summary>The file picker and the preview window of the import from the PowerShell app. A test replaces it.</summary>
    public IPowerShellImportPrompts ImportPrompts { get; set; } = new ApplicationPackagerUI.Views.Windows.PowerShellImportPrompts();

    /// <summary>
    /// Settings, General: reads AppPackager.preferences.json of the PowerShell app, shows what it would change and, after the operator accepts, writes the
    /// differing settings to the saved settings and reloads the page. Credentials are never imported and the PowerShell file is not changed.
    /// </summary>
    [RelayCommand]
    private void ImportFromPowerShell()
    {
        var flow = new PowerShellImportFlow(_settingsService, ImportPrompts,
            () => [_settingsService.Load().PackagersRoot, PackagersRoot, _discoveryService.ResolvePackagersRoot(), System.IO.Path.Combine(AppContext.BaseDirectory, "Packagers")]);
        PowerShellImportResult result;
        try
        {
            result = flow.Run();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _snackbarService.Show("Import", "The settings were not imported. " + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(6));
            return;
        }

        if (result.Written) LoadSettings();
        _snackbarService.Show("Import", result.Message, result.Written ? Wpf.Ui.Controls.ControlAppearance.Success : Wpf.Ui.Controls.ControlAppearance.Secondary,
            new SymbolIcon(result.Written ? SymbolRegular.Checkmark24 : SymbolRegular.Info24), TimeSpan.FromSeconds(6));
    }

    /// <summary>Re-reads the store after another surface (the setup window) has written to it.</summary>
    public void ReloadFromStore() => LoadSettings();

    /// <summary>Rebuilds the application grid from the applications the App Packager page shows. The edits that are not saved are kept.</summary>
    [RelayCommand]
    public void RefreshSupersedenceRows()
    {
        if (OneClickRows.Count == 0) RefreshOneClickRows();
        _work.Supersedence = _supersedenceWork;
        _work.OneClickRowOf = uid => OneClickRows.FirstOrDefault(r => string.Equals(r.Uid, uid, StringComparison.OrdinalIgnoreCase));
        _work.DefaultDestinations = () => OneClickDefaultDestinations;
        _profileCache.Clear();
        _work.ProfileOf = row =>
        {
            if (_profileCache.TryGetValue(row.ApplicationId, out var state)) return state;
            try { state = GridProfileFields.Read(ApplicationPackagerEngine.Services.Workbench.WorkbenchStore.Open(), row.ApplicationId, row.DefinitionId); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
            { state = GridProfileFields.State.Empty; }
            return _profileCache[row.ApplicationId] = state;
        };
        _cellsRefreshing = true;
        try
        {
            var selected = new HashSet<string>(SupersedenceRows.Where(r => r.IsSelected).Select(r => r.Uid), StringComparer.OrdinalIgnoreCase);
            SupersedenceRows.Clear();
            foreach (var p in _packagesViewModel.Packagers.OrderBy(p => p.Application, StringComparer.OrdinalIgnoreCase))
            {
                var facts = _packagesViewModel.GridFactsOf(p);
                if (facts is null) continue;
                var row = new SupersedenceRow
                {
                    Uid = p.Uid, ApplicationId = facts.ApplicationId, DefinitionId = facts.DefinitionId, Application = p.Application, Vendor = p.Vendor,
                    Architecture = facts.Architecture, OffersArchitecture = facts.OffersArchitecture, OffersInstallScope = facts.OffersInstallScope,
                    OffersNetworkSplit = facts.OffersNetworkSplit, InstallerTypes = facts.InstallerTypes ?? [], WsusNotSupported = p.WsusNotSupported,
                    IsSelected = selected.Contains(p.Uid)
                };
                RefreshCells(row);
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SupersedenceRow.IsSelected)) OnPropertyChanged(nameof(SupersedenceSelectedCount)); };
                row.Cells.ValueSet += id => OnCellEdited(row, id);
                SupersedenceRows.Add(row);
            }
        }
        finally { _cellsRefreshing = false; }
        OnPropertyChanged(nameof(SupersedenceSelectedCount));
    }

    /// <summary>Reads every cell of a row from the working copies: the value, whether it can be edited, and the tooltip (the reason when it does not apply).</summary>
    private void RefreshCells(SupersedenceRow row)
    {
        var was = _cellsRefreshing;
        _cellsRefreshing = true;
        try
        {
            foreach (var column in ApplicationColumns.All)
            {
                var reason = column.NotApplicable(_work, row);
                var value = column.Get(_work, row);
                if (column.Choices is { } choices)
                {
                    // The same list object each time, so the cell does not reset its selection; a fixed value is a list of its own.
                    var list = choices.Contains(value) ? choices : [value];
                    var current = row.Lists[column.Id];
                    if (current is null || !current.SequenceEqual(list)) row.Lists[column.Id] = list;
                }
                row.Cells[column.Id] = value;
                row.Editable[column.Id] = reason is null;
                row.Tips[column.Id] = reason ?? column.Tooltip;
            }
        }
        finally { _cellsRefreshing = was; }
    }

    /// <summary>The person changed a cell: write the value through the column, then read the row again (a change can lock or free another cell).</summary>
    private void OnCellEdited(SupersedenceRow row, string columnId)
    {
        if (_cellsRefreshing || ApplicationColumns.Find(columnId) is not { } column) return;
        // A cell whose list changed reports a null selection: that is not an edit.
        if (row.Cells[columnId] is { } edited && column.NotApplicable(_work, row) is null) column.Set(_work, row, edited);
        RefreshCells(row);
        RefreshDirtyState();
    }

    /// <summary>Applies the chosen value of the chosen column to the rows of the chosen scope. A row that the setting does not apply to keeps its value.</summary>
    private int ApplyBulk(IEnumerable<SupersedenceRow> rows)
    {
        if (ApplicationColumns.All.FirstOrDefault(c => c.Header == BulkColumn) is not { } column) return 0;
        using var hold = HoldDirtyState();
        var changed = 0;
        foreach (var row in rows.ToList())
        {
            if (column.NotApplicable(_work, row) is not null) continue;
            if (column.Set(_work, row, BulkValue)) changed++;
            RefreshCells(row);
        }
        return changed;
    }

    /// <summary>Applies the chosen value of the chosen column to the applications of the chosen scope.</summary>
    [RelayCommand]
    private void ApplyBulkNow()
    {
        IEnumerable<SupersedenceRow> rows = BulkScope switch
        {
            "All applications" => SupersedenceRows,
            "Filtered applications" => SupersedenceRows.Where(MatchesFilter),
            _ => SupersedenceRows.Where(r => r.IsSelected)
        };
        ApplyBulk(rows);
    }

    /// <summary>Select all or none of the applications that the grid shows.</summary>
    [RelayCommand]
    private void CheckAllApplications(string? check)
    {
        var on = string.Equals(check, "True", StringComparison.OrdinalIgnoreCase);
        using var hold = HoldDirtyState();
        foreach (var row in SupersedenceRows.Where(MatchesFilter)) row.IsSelected = on;
    }

    /// <summary>None: every column of every application goes back to its default.</summary>
    [RelayCommand]
    private void ResetAllApplications()
    {
        using var hold = HoldDirtyState();
        foreach (var row in SupersedenceRows)
        {
            foreach (var column in ApplicationColumns.All)
                if (column.NotApplicable(_work, row) is null) column.Set(_work, row, column.ResetValue);
            RefreshCells(row);
        }
    }

    /// <summary>Writes the Workbench profile fields that the grid edited (runtime, reboot behavior), after the saved conditions are migrated.</summary>
    private void WriteProfileFields()
    {
        try
        {
            var store = ApplicationPackagerEngine.Services.Workbench.WorkbenchStore.Open();
            foreach (var (applicationId, fields) in _work.ProfilePending.ToList())
                GridProfileFields.Write(store, applicationId, _work.ProfileDefinition[applicationId], fields);
            _work.ClearProfileEdits();
            _profileCache.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        {
            _snackbarService.Show("Settings", "The Workbench profile fields were not saved. " + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(6));
        }
    }

    /// <summary>The saved order, widths and sort of the Application Settings grid; null when the operator changed none.</summary>
    public ApplicationPackagerUI.Helpers.PackagesColumnLayout? ApplicationGridLayout => _settingsService?.Load().ApplicationSettingsGridLayout;

    /// <summary>Saves the layout at once; it is not part of Save Settings.</summary>
    public void SaveApplicationGridLayout(ApplicationPackagerUI.Helpers.PackagesColumnLayout layout)
    {
        if (_settingsService is null) return;
        try
        {
            var settings = _settingsService.Load();
            settings.ApplicationSettingsGridLayout = layout;
            _settingsService.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _snackbarService.Show("Settings", "The column layout was not saved. " + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(6));
        }
    }

    /// <summary>Shows or hides one column of the grid (the column chooser). The choice is saved at once and is not part of Save Settings.</summary>
    public void SetColumnVisible(string id, bool visible)
    {
        if (visible) VisibleColumnIds.Add(id); else VisibleColumnIds.Remove(id);
        try
        {
            var settings = _settingsService.Load();
            settings.ApplicationSettingsColumns = ApplicationColumns.ToSave(VisibleColumnIds);
            _settingsService.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _snackbarService.Show("Settings", "The column choice was not saved. " + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(6));
        }
    }

    partial void OnSupersedenceModeChanged(string value)
    {
        _supersedenceWork.Mode = value;
        foreach (var row in SupersedenceRows) RefreshCells(row);
    }

    /// <summary>
    /// Rebuilds the One Click grid from the applications the Packages page shows, so a
    /// hidden application cannot be tracked. Called when the page opens and on demand.
    /// </summary>
    [RelayCommand]
    public void RefreshOneClickRows()
    {
        var stored = _settingsService.Load();
        var oneClick = stored.OneClick;
        var tracked = new HashSet<string>(oneClick.TrackedApplications, StringComparer.OrdinalIgnoreCase);
        var planSettings = OneClickSettingsMap.PlanSettings(stored, consoleFound: true);
        OneClickRows.Clear();
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _packagesViewModel.Packagers.OrderBy(p => p.Application, StringComparer.OrdinalIgnoreCase))
        {
            listed.Add(p.Uid);
            var (set, _) = ApplicationPackagerEngine.Services.OneClick.OneClickPlanner.DestinationsFor(planSettings, p.Uid);
            var row = new OneClickRow
            {
                Uid = p.Uid,
                Application = p.Application,
                Vendor = p.Vendor,
                Tracked = tracked.Contains(p.Uid),
                CadenceDisplay = oneClick.CadenceOverrides.TryGetValue(p.Uid, out var days) ? days.ToString() : "",
                ConfigMgr = set.ConfigMgr,
                Wsus = set.Wsus,
                Intune = set.Intune
            };
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OneClickRow.Tracked)) OnPropertyChanged(nameof(OneClickTrackedCount));
                RefreshDirtyState();
            };
            OneClickRows.Add(row);
        }
        _unlistedDestinations = oneClick.Destinations.Where(kv => !listed.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(OneClickTrackedCount));
        // The rows are the saved ones again.
        AdoptSection(OneClickRowPrefix);
    }

    /// <summary>The One Click default destinations the boxes hold.</summary>
    public DestinationSet OneClickDefaultDestinations => new(OneClickDefaultConfigMgr, OneClickDefaultWsus, OneClickDefaultIntune);

    [RelayCommand]
    private void TrackAllOneClick()
    {
        using var hold = HoldDirtyState();
        foreach (var row in OneClickRows) row.Tracked = true;
    }

    [RelayCommand]
    private void TrackNoneOneClick()
    {
        using var hold = HoldDirtyState();
        foreach (var row in OneClickRows) row.Tracked = false;
    }

    private void LoadSettings()
    {
        _loadingSettings = true;
        try { ReadStoreIntoBuffer(); }
        finally { _loadingSettings = false; }
        _hasPendingEntry = false;
        AdoptBaseline();
        RefreshDirtyState();
    }

    private void ReadStoreIntoBuffer()
    {
        var s = _settingsService.Load();

        CompanyName = s.CompanyName;
        CheckForUpdatesAtStartup = s.CheckForUpdatesAtStartup;
        ShowPackIcons = s.ShowPackIcons;
        UseWindowsProxy = s.UseWindowsProxy;
        SiteCode = s.SiteCode;
        ProviderMachine = s.ProviderMachine;
        Discovery.Load(s);
        FileShareRoot = s.FileShareRoot;
        DownloadRoot = s.DownloadRoot;
        RefreshStagingStatus();
        PackagersRoot = s.PackagersRoot;
        EstimatedRuntimeMins = s.EstimatedRuntimeMins;
        MaximumRuntimeMins = s.MaximumRuntimeMins;
        var content = DeploymentTypeContentOptions.Resolve(s.ContentFallback, s.SlowNetworkDeploymentMode);
        ContentFallback = content.ContentFallback ? DeploymentTypeContentOptions.Allow : DeploymentTypeContentOptions.Deny;
        SlowNetworkDeploymentMode = content.SlowNetworkDeploymentMode;
        TitleOptions.Load(s.IncludeVersionInTitle, s.RemoveVersionFromTitle, s.AppendArchitectureToTitle);
        Signing.Load(s.ScriptSigning);
        M365Channel = s.M365Channel;

        ContentLayout = ContentLayouts.Normalize(s.ContentLayout);
        AutoDistribute = s.ContentDistribution.AutoDistribute;
        DpGroupName = s.ContentDistribution.DpGroupName;
        DeployToTestCollection = s.ContentDistribution.DeployToTestCollection;
        TestCollectionName = s.ContentDistribution.TestCollectionName;
        TestCollectionIsUser = s.ContentDistribution.TestCollectionIsUser;
        CreateTestCollectionIfMissing = s.ContentDistribution.CreateTestCollectionIfMissing;
        VerifyShareContent = s.ContentDistribution.VerifyShareContent;

        var systems = s.Systems ?? new SystemsInUse();
        UseConfigMgr = systems.ConfigMgr;
        UseIntune = systems.Intune;
        UseWsus = systems.Wsus;
        _loadedSystems = new SystemsInUse { ConfigMgr = systems.ConfigMgr, Intune = systems.Intune, Wsus = systems.Wsus };
        Wsus.Load(s.Wsus);

        OneClickAction = OneClickActions.Normalize(s.OneClick.Action);
        OneClickForce = s.OneClick.ForceOnLaunch;
        OneClickCadenceDays = s.OneClick.DefaultCadenceDays > 0 ? s.OneClick.DefaultCadenceDays : 7;
        var defaults = s.OneClick.DefaultDestinations ?? DestinationSet.FromTarget(s.Intune.DeploymentTarget);
        OneClickDefaultConfigMgr = defaults.ConfigMgr;
        OneClickDefaultWsus = defaults.Wsus;
        OneClickDefaultIntune = defaults.Intune;
        OneClickOnExisting = ApplicationPackagerEngine.Services.OneClick.OneClickOnExisting.Normalize(s.OneClick.OnExisting);
        RefreshOneClickRows();
        SkipConfigReview = s.SkipConfigReview;
        ReloadInstallParameters(s);

        CwaSwitches = CompleteSwitches(s.CitrixSwitches);
        CwaPreview = "";
        foreach (var row in LocalSourceRows)
            row.Path = s.LocalSourceFolders.TryGetValue(row.Key, out var folder) ? folder : "";
        foreach (var row in SideFileRows)
            row.Path = s.SideFiles.TryGetValue(row.Key, out var file) ? file : "";

        IntuneTenantId = s.Intune.TenantId;
        IntuneClientId = s.Intune.ClientId;
        IntuneCloud = ApplicationPackagerEngine.Services.IntuneCloudEnvironment.DisplayName(s.Intune.Cloud);
        var storedRelease = ApplicationPackagerEngine.Services.IntuneWindowsReleases.Resolve(s.Intune.MinimumWindowsRelease);
        IntuneWindowsReleaseChoices = ApplicationPackagerEngine.Services.IntuneWindowsReleases.Known.Contains(storedRelease)
            ? ApplicationPackagerEngine.Services.IntuneWindowsReleases.Known
            : [.. ApplicationPackagerEngine.Services.IntuneWindowsReleases.Known, storedRelease];
        IntuneMinimumWindowsRelease = storedRelease;
        var supersedence = s.Supersedence ?? new();
        ConfigMgrVersionRule = ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.TryParseRule(supersedence.ConfigMgrVersionRule, out var cmRule)
            ? ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.Text(cmRule) : "Minimum";
        IntuneVersionRule = ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.TryParseRule(supersedence.IntuneVersionRule, out var inRule)
            ? ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.Text(inRule) : "Minimum";
        SupersedenceMode = ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.TryParseMode(supersedence.Mode, out var siteMode)
            ? ApplicationPackagerEngine.Services.Supersedence.SupersedenceNames.Text(siteMode) : "Off";
        _supersedenceWork = ApplicationPackagerEngine.Services.Supersedence.SupersedenceGrid.Copy(supersedence);
        _supersedenceWork.Mode = SupersedenceMode;
        _work.Supersedence = _supersedenceWork;
        _work.Conditions = ApplicationGridSettings.Copy(s.DeploymentConditions);
        _work.Commands = ApplicationGridSettings.CopyCommands(s.CommandOverrides);
        _work.Distribution = s.DistributionOverrides.ToDictionary(kv => kv.Key,
            kv => new ApplicationDistribution { DpGroupName = kv.Value.DpGroupName, TestCollectionName = kv.Value.TestCollectionName }, StringComparer.OrdinalIgnoreCase);
        _work.DistributionTouched.Clear();
        _work.ConditionsTouched.Clear();
        _work.CommandsTouched.Clear();
        _work.ClearProfileEdits();
        if (SupersedenceRows.Count > 0) RefreshSupersedenceRows();
        IntuneClientSecret = "";
        HasStoredIntuneSecret = !string.IsNullOrWhiteSpace(s.Intune.ClientSecretProtected);

        s.Vulnerability ??= new VulnerabilitySettings();
        NvdApiKey = "";
        RemoveNvdApiKey = false;
        HasStoredNvdApiKey = !string.IsNullOrWhiteSpace(s.Vulnerability.NvdApiKeyProtected);
        GitHubToken = "";
        RemoveGitHubToken = false;
        HasStoredGitHubToken = !string.IsNullOrWhiteSpace(s.GitHubTokenProtected);
        LookupCvesAfterCheckMecm = s.Vulnerability.LookupAfterCheckCm;

        if (Enum.TryParse<ApplicationTheme>(s.Theme, out var theme))
            CurrentTheme = theme;
    }

    [RelayCommand]
    private void SaveSettings()
    {
        var s = _settingsService.Load();
        var clearDismissed = Discovery.ClearPending;
        var dismissedCount = Discovery.DismissedCount;
        // A different site code is a different site: switch to it (or add it) first. The page then shows that site's values and nothing is
        // written into either site, so the values of the previous site cannot reach the new one.
        if (_siteManager is not null && ApplicationPackagerEngine.Services.SiteContext.IsActive
            && SiteCode.Trim().Length > 0 && !string.Equals(SiteCode.Trim(), (s.SiteCode ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
        {
            var result = _siteManager.AddSite(SiteCode, ProviderMachine, null,
                existing => SiteReusePrompt.Ask(System.Windows.Application.Current?.MainWindow, existing));
            _snackbarService.Show("Site", result.Succeeded
                    ? result.Message + " Review the settings of this site and save again if you changed anything."
                    : result.Message,
                result.Succeeded ? Wpf.Ui.Controls.ControlAppearance.Success : Wpf.Ui.Controls.ControlAppearance.Caution,
                new SymbolIcon(result.Succeeded ? SymbolRegular.Checkmark24 : SymbolRegular.Warning24), TimeSpan.FromSeconds(6));
            if (!result.Succeeded) SiteCode = s.SiteCode ?? "";
            return;
        }
        var siteBefore = SiteIdentity.Key(s.SiteCode, s.ProviderMachine);

        s.CompanyName = CompanyName;
        s.CheckForUpdatesAtStartup = CheckForUpdatesAtStartup;
        s.ShowPackIcons = ShowPackIcons;
        s.UseWindowsProxy = UseWindowsProxy;
        s.SiteCode = SiteCode;
        s.ProviderMachine = ProviderMachine.Trim();
        Discovery.ApplyTo(s);
        s.FileShareRoot = FileShareRoot;
        s.DownloadRoot = DownloadRoot;
        s.PackagersRoot = PackagersRoot;
        s.EstimatedRuntimeMins = (int)(EstimatedRuntimeMins ?? 15);
        s.MaximumRuntimeMins = (int)(MaximumRuntimeMins ?? 30);
        s.ContentFallback = ContentFallback == DeploymentTypeContentOptions.Deny ? DeploymentTypeContentOptions.Deny : DeploymentTypeContentOptions.Allow;
        s.SlowNetworkDeploymentMode = SlowNetworkDeploymentMode == DeploymentTypeContentOptions.DoNothing ? DeploymentTypeContentOptions.DoNothing : DeploymentTypeContentOptions.Download;
        (s.IncludeVersionInTitle, s.RemoveVersionFromTitle) = TitleOptions.ToSettings();
        s.AppendArchitectureToTitle = TitleOptions.AppendArchitectureToTitle;
        s.ScriptSigning = Signing.ToPolicy();
        s.M365Channel = M365Channel;
        s.Theme = CurrentTheme.ToString();

        s.ContentLayout = ContentLayouts.Normalize(ContentLayout);
        s.ContentDistribution = new ContentDistributionSettings
        {
            AutoDistribute = AutoDistribute,
            DpGroupName = DpGroupName.Trim(),
            DeployToTestCollection = DeployToTestCollection,
            TestCollectionName = TestCollectionName.Trim(),
            TestCollectionIsUser = TestCollectionIsUser,
            CreateTestCollectionIfMissing = CreateTestCollectionIfMissing,
            VerifyShareContent = VerifyShareContent,
        };

        s.Systems = new SystemsInUse { ConfigMgr = UseConfigMgr, Intune = UseIntune, Wsus = UseWsus };
        s.Wsus = Wsus.ToSettings();

        s.SkipConfigReview = SkipConfigReview;
        foreach (var group in InstallParameterGroups)
            s.InstallerSettingValues[group.DefinitionId] = new Dictionary<string, string>(group.Values);

        var defaultCadence = (int)(OneClickCadenceDays ?? 7);
        var defaults = OneClickDefaultDestinations;
        var destinations = OneClickSettingsMap.RowsThatDiffer(OneClickRows.Select(r => (r.Uid, r.Destinations)), defaults);
        foreach (var (key, set) in _unlistedDestinations) destinations.TryAdd(key, set);
        var (tracked, cadenceOverrides) = OneClickSettingsMap.TrackedAndCadence(
            OneClickRows.Select(r => (r.Uid, r.Tracked, r.CadenceOverride)).ToList(), defaultCadence, s.OneClick);
        s.OneClick = new OneClickSettings
        {
            Action = OneClickActions.Normalize(OneClickAction),
            ForceOnLaunch = OneClickForce,
            DefaultCadenceDays = defaultCadence > 0 ? defaultCadence : 7,
            TrackedApplications = tracked,
            CadenceOverrides = cadenceOverrides,
            Destinations = destinations,
            DefaultDestinations = defaults,
            OnExisting = ApplicationPackagerEngine.Services.OneClick.OneClickOnExisting.Normalize(OneClickOnExisting)
        };
        // The name of the destination combination, for the code paths that read one target name.
        s.Intune.DeploymentTarget = DeploymentTargets.Normalize(defaults.ToTargetName());
        // The Systems in Use check boxes derive the stored target. When they changed in this edit, their combination is also the One Click defaults.
        var fromSystems = new SystemsInUse { ConfigMgr = UseConfigMgr, Intune = UseIntune, Wsus = UseWsus };
        s.Intune.DeploymentTarget = fromSystems.ToTargetName();
        var systemsChanged = _loadedSystems is not null
            && (_loadedSystems.ConfigMgr != UseConfigMgr || _loadedSystems.Intune != UseIntune || _loadedSystems.Wsus != UseWsus);
        if (systemsChanged)
            s.OneClick.DefaultDestinations = DestinationSet.FromTarget(s.Intune.DeploymentTarget);

        s.CitrixSwitches = TrimSwitches(CwaSwitches);
        s.Cwa = null;
        foreach (var row in LocalSourceRows)
            SetOrRemove(s.LocalSourceFolders, row.Key, row.Path);
        foreach (var row in SideFileRows)
            SetOrRemove(s.SideFiles, row.Key, row.Path);
        s.Intune.TenantId = IntuneTenantId.Trim();
        s.Intune.ClientId = IntuneClientId.Trim();
        s.Intune.Cloud = ApplicationPackagerEngine.Services.IntuneCloudEnvironment.Normalize(IntuneCloud);
        s.Intune.MinimumWindowsRelease = ApplicationPackagerEngine.Services.IntuneWindowsReleases.Resolve(IntuneMinimumWindowsRelease);
        s.Supersedence ??= new();
        s.Supersedence.ConfigMgrVersionRule = ConfigMgrVersionRule;
        s.Supersedence.IntuneVersionRule = IntuneVersionRule;
        s.Supersedence.Mode = SupersedenceMode;
        s.Supersedence.TitleOverrides = ApplicationPackagerEngine.Services.Supersedence.SupersedenceGrid.Copy(_supersedenceWork).TitleOverrides;
        // Only the applications that the grid touched are written; the saved conditions of the others stay as they are.
        foreach (var id in _work.ConditionsTouched)
        {
            var edited = ApplicationGridSettings.Find(_work.Conditions, id);
            var stored = s.DeploymentConditions.Keys.FirstOrDefault(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase));
            if (stored is not null) s.DeploymentConditions.Remove(stored);
            if (edited is not null) s.DeploymentConditions[id] = ApplicationGridSettings.Copy(new() { [id] = edited })[id];
        }
        foreach (var id in _work.CommandsTouched)
        {
            var stored = s.CommandOverrides.Keys.FirstOrDefault(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase));
            if (stored is not null) s.CommandOverrides.Remove(stored);
            if (_work.Commands.TryGetValue(id, out var edited)) s.CommandOverrides[id] = new CommandOverrideEntry { Install = edited.Install, Uninstall = edited.Uninstall };
        }
        foreach (var id in _work.DistributionTouched)
        {
            var stored = s.DistributionOverrides.Keys.FirstOrDefault(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase));
            if (stored is not null) s.DistributionOverrides.Remove(stored);
            if (_work.Distribution.TryGetValue(id, out var own))
                s.DistributionOverrides[id] = new ApplicationDistribution { DpGroupName = own.DpGroupName, TestCollectionName = own.TestCollectionName };
        }
        var conditionsChanged = _work.ConditionsTouched.Count > 0 || _work.CommandsTouched.Count > 0;
        var profileChanged = _work.ProfilePending.Count > 0;
        // An empty box keeps the stored secret; a typed value replaces it, DPAPI-protected for
        // the current Windows user. The plaintext never reaches settings.json.
        if (!string.IsNullOrEmpty(IntuneClientSecret))
            s.Intune.ClientSecretProtected = IntuneSecretProtector.Protect(IntuneClientSecret);

        s.Vulnerability ??= new VulnerabilitySettings();
        s.Vulnerability.LookupAfterCheckCm = LookupCvesAfterCheckMecm;
        // The plaintext key never reaches settings.json.
        if (!string.IsNullOrWhiteSpace(NvdApiKey)) s.Vulnerability.NvdApiKeyProtected = NvdApiKeyStore.Protect(NvdApiKey);
        else if (RemoveNvdApiKey) s.Vulnerability.NvdApiKeyProtected = "";
        // The GitHub token: an empty box keeps the saved one, a typed value replaces it (DPAPI, never the plaintext in settings.json).
        var gitHubTokenChanged = !string.IsNullOrWhiteSpace(GitHubToken) || (RemoveGitHubToken && !string.IsNullOrEmpty(s.GitHubTokenProtected));
        if (!string.IsNullOrWhiteSpace(GitHubToken)) s.GitHubTokenProtected = GitHubTokenStore.Protect(GitHubToken);
        else if (RemoveGitHubToken) s.GitHubTokenProtected = "";

        // Write first. The typed secret and key stay in their boxes, and the stored flags stay as they were,
        // until the file holds them; a failed write then loses nothing the operator typed.
        try
        {
            _settingsService.SaveOperatorEdit(s);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // Nothing was written, so a pending Clear list stays pending.
            Discovery.DismissedCount = dismissedCount;
            Discovery.ClearPending = clearDismissed;
            _snackbarService.Show("Settings", "The settings were not saved. " + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,
                new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(6));
            return;
        }
        // Only a write that succeeded ends the pending edits: a save that is tried again writes them.
        _work.DistributionTouched.Clear();
        if (conditionsChanged)
        {
            _work.ConditionsTouched.Clear();
            _work.CommandsTouched.Clear();
            // A Migrated profile outranks the saved map: bring it up to date now, so a run in this session reads the grid.
            ApplicationGridSettings.RefreshMigratedProfiles(s, _discoveryService.ResolvePackagersRoot());
        }
        if (profileChanged) WriteProfileFields();
        // The allowance of a staging folder ends when the folder changes.
        StagingAllowanceStore.RemoveAllExcept(s.DownloadRoot);
        RefreshStagingStatus();
        IntuneClientSecret = "";
        HasStoredIntuneSecret = !string.IsNullOrWhiteSpace(s.Intune.ClientSecretProtected);
        Discovery.AfterSave(s);
        NvdApiKey = "";
        RemoveNvdApiKey = false;
        HasStoredNvdApiKey = !string.IsNullOrWhiteSpace(s.Vulnerability.NvdApiKeyProtected);
        GitHubToken = "";
        RemoveGitHubToken = false;
        HasStoredGitHubToken = !string.IsNullOrWhiteSpace(s.GitHubTokenProtected);
        // The next request resolves the token again, and the status row shows where it came from; only a changed token needs it.
        if (gitHubTokenChanged)
        {
            ApplicationPackagerEngine.Scrapers.GitHubAuth.Reset();
            _ = RefreshGitHubApiStatusAsync();
        }

        // The boxes and the rows show what the file now holds: new Systems in Use also set the One Click defaults.
        _loadedSystems = new SystemsInUse { ConfigMgr = UseConfigMgr, Intune = UseIntune, Wsus = UseWsus };
        if (systemsChanged && s.OneClick.DefaultDestinations is { } derived)
        {
            using var hold = HoldDirtyState();
            OneClickDefaultConfigMgr = derived.ConfigMgr;
            OneClickDefaultWsus = derived.Wsus;
            OneClickDefaultIntune = derived.Intune;
            RefreshOneClickRows();
            if (SupersedenceRows.Count > 0) RefreshSupersedenceRows();
        }
        AdoptSavedBaseline(s);
        RefreshDirtyState();

        ThemeApplier.Apply(s.Theme);
        RefreshPublishState();
        _packagesViewModel.RefreshIcons();
        // ConfigMgr versions and compare results describe one site.
        if (SiteIdentity.Key(s.SiteCode, s.ProviderMachine) != siteBefore)
            _packagesViewModel.ForgetSiteResults();

        _prefsSync.SyncPackagerPreferences(s.CompanyName, s.SideFiles);
        _prefsSync.SyncCwaSettings(s.CitrixSwitches);

        _snackbarService.Show("Settings", "Settings saved.", Wpf.Ui.Controls.ControlAppearance.Success,
            new SymbolIcon(SymbolRegular.Checkmark24), TimeSpan.FromSeconds(2));
        // Replace and uninstall with the version rule Minimum is refused by every publish: say so now, not at the first package run.
        if (ApplicationPackagerEngine.Services.Supersedence.SupersedenceSettingsEditor.RefusedCombinations(s.Supersedence) is { Count: > 0 } refused)
            _snackbarService.Show("Settings",
                $"Replace and uninstall needs the ConfigMgr version rule Exact, so a package run refuses {string.Join(", ", refused.Take(3))}{(refused.Count > 3 ? $" and {refused.Count - 3} more" : "")}. Set the version rule to Exact or the mode to Replace.",
                Wpf.Ui.Controls.ControlAppearance.Caution, new SymbolIcon(SymbolRegular.Warning24), TimeSpan.FromSeconds(10));
    }

    [RelayCommand]
    private void ChangeTheme(string themeParameter)
    {
        if (ThemeApplier.Resolve(themeParameter) is { } theme)
        {
            CurrentTheme = theme;
            ThemeApplier.Apply(theme);
        }
    }

    [RelayCommand]
    private void BrowseDownloadRoot()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Select Download Root Folder",
            InitialDirectory = DownloadRoot
        };
        if (dialog.ShowDialog() == true)
            DownloadRoot = dialog.FolderName;
    }

    [RelayCommand]
    private void BrowsePackagersRoot()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Select Packagers Folder",
            InitialDirectory = PackagersRoot
        };
        if (dialog.ShowDialog() == true)
            PackagersRoot = dialog.FolderName;
    }
}
