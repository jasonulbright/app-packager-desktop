using System.Globalization;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerUI.ViewModels.Windows;

/// <summary>
/// The Setup window, opened from the setup checklist or from More, Setup. Step one picks the systems in use, step two shows the fields those
/// systems need. Save writes through the same settings persistence the Settings page uses,
/// so it applies without a restart, and every selected system becomes a default One Click
/// destination.
/// </summary>
public partial class SetupWindowViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly IPublishActionHost _packagesViewModel;
    private readonly ISettingsReload _settingsViewModel;
    private bool _portAuto = true;
    private bool _settingPort;

    private ((bool ConfigMgr, bool Intune, bool Wsus, bool Ssl) Boxes, (string Site, string Provider, string Share, string Download) Paths,
        (string Tenant, string Client, bool Secret) Intune, (string Server, string Port) Wsus) _opened;
    private bool _skipWaits;

    [ObservableProperty] private int _currentStep = 1;
    [ObservableProperty] private bool _useConfigMgr = true;
    [ObservableProperty] private bool _useIntune;
    [ObservableProperty] private bool _useWsus;
    [ObservableProperty] private bool _dontShowAgain;

    [ObservableProperty] private string _siteCode = "";
    [ObservableProperty] private string _providerMachine = "";
    [ObservableProperty] private string _fileShareRoot = "";
    [ObservableProperty] private string _downloadRoot = "";

    [ObservableProperty] private string _intuneTenantId = "";
    [ObservableProperty] private string _intuneClientId = "";

    /// <summary>Entry only. Empty on save keeps the stored secret; a typed value replaces it.</summary>
    [ObservableProperty] private string _intuneClientSecret = "";

    [ObservableProperty] private bool _hasStoredIntuneSecret;

    [ObservableProperty] private string _wsusServerName = "";
    [ObservableProperty] private string _wsusPort = WsusSettings.HttpPort.ToString(CultureInfo.InvariantCulture);
    [ObservableProperty] private bool _wsusUseSsl;

    /// <summary>With a site active the site code is the code of its folder: only the site switcher changes it, and a save here would be ignored.</summary>
    public bool SiteCodeLocked => ApplicationPackagerEngine.Services.SiteContext.IsActive;

    public bool ShowMecmFields => UseConfigMgr;
    public bool ShowIntuneFields => UseIntune;
    public bool ShowWsusFields => UseWsus;
    public bool ShowNoFields => !UseConfigMgr && !UseIntune && !UseWsus;

    public string IntuneSecretHint => HasStoredIntuneSecret
        ? "Stored — leave empty to keep it"
        : "Not set";

    /// <summary>Raised when the window should close; true when settings were saved.</summary>
    public event EventHandler<bool>? CloseRequested;

    public SetupWindowViewModel(
        SettingsService settingsService,
        IPublishActionHost packagesViewModel,
        ISettingsReload settingsViewModel)
    {
        _settingsService = settingsService;
        _packagesViewModel = packagesViewModel;
        _settingsViewModel = settingsViewModel;

        var s = _settingsService.Load();
        var systems = s.Systems ?? new SystemsInUse();
        UseConfigMgr = systems.ConfigMgr;
        UseIntune = systems.Intune;
        UseWsus = systems.Wsus;
        SiteCode = s.SiteCode;
        ProviderMachine = s.ProviderMachine;
        FileShareRoot = s.FileShareRoot;
        DownloadRoot = s.DownloadRoot;
        IntuneTenantId = s.Intune.TenantId;
        IntuneClientId = s.Intune.ClientId;
        HasStoredIntuneSecret = !string.IsNullOrWhiteSpace(s.Intune.ClientSecretProtected);
        _settingPort = true;
        try
        {
            WsusServerName = s.Wsus.ServerName;
            WsusPort = s.Wsus.PortNumber.ToString(CultureInfo.InvariantCulture);
            _portAuto = WsusPort is "8530" or "8531";
            WsusUseSsl = s.Wsus.UseSsl;
        }
        finally { _settingPort = false; }
        MarkSaved();
    }

    private void MarkSaved() => _opened = Entries();

    /// <summary>
    /// What Save would take from the window. The typed secret is not copied: only that its box is not empty.
    /// </summary>
    private ((bool, bool, bool, bool), (string, string, string, string), (string, string, bool), (string, string)) Entries() => (
        (UseConfigMgr, UseIntune, UseWsus, WsusUseSsl),
        (SiteCode.Trim(), ProviderMachine.Trim(), FileShareRoot.Trim(), DownloadRoot.Trim()),
        (IntuneTenantId.Trim(), IntuneClientId.Trim(), IntuneClientSecret.Length > 0),
        (WsusServerName.Trim(), WsusPort.Trim()));

    /// <summary>True when the window holds a choice or a typed value that is not saved. A value that is changed back reads as clean.</summary>
    public bool HasUnsavedEntries => !Entries().Equals(_opened);

    /// <summary>
    /// The typed values that Save would drop: a port that is not a port, and the changed values of a system that is not selected.
    /// </summary>
    public IReadOnlyList<string> ValuesSaveCannotStore()
    {
        var lost = new List<string>();
        if (UseWsus && WsusPort.Trim() != _opened.Wsus.Port && TypedPort() is null)
            lost.Add("the WSUS port, which must be a number from 1 to 65535");
        if (!UseConfigMgr && (SiteCode.Trim(), ProviderMachine.Trim(), FileShareRoot.Trim()) != (_opened.Paths.Site, _opened.Paths.Provider, _opened.Paths.Share))
            lost.Add("the ConfigMgr values, because ConfigMgr is not selected");
        if (!UseIntune && (IntuneClientSecret.Length > 0 || (IntuneTenantId.Trim(), IntuneClientId.Trim()) != (_opened.Intune.Tenant, _opened.Intune.Client)))
            lost.Add("the Intune values, because Intune is not selected");
        if (!UseWsus && (WsusServerName.Trim(), WsusPort.Trim()) != (_opened.Wsus.Server, _opened.Wsus.Port))
            lost.Add("the WSUS values, because WSUS is not selected");
        return lost;
    }

    /// <summary>What the window reads as saved after a Save: the entries, with the earlier value in place of each one that Save drops.</summary>
    private ((bool, bool, bool, bool), (string, string, string, string), (string, string, bool), (string, string)) StoredEntries()
    {
        var (boxes, paths, intune, wsus) = Entries();
        if (!UseConfigMgr) paths = (_opened.Paths.Site, _opened.Paths.Provider, _opened.Paths.Share, paths.Item4);
        intune = UseIntune ? (intune.Item1, intune.Item2, false) : (_opened.Intune.Tenant, _opened.Intune.Client, false);
        if (!UseWsus) wsus = _opened.Wsus;
        else if (TypedPort() is null) wsus = (wsus.Item1, _opened.Wsus.Port);
        return (boxes, paths, intune, wsus);
    }

    private int? TypedPort() =>
        int.TryParse(WsusPort.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535 ? port : null;

    partial void OnUseConfigMgrChanged(bool value) => NotifyGroups();
    partial void OnUseIntuneChanged(bool value) => NotifyGroups();
    partial void OnUseWsusChanged(bool value) => NotifyGroups();

    private void NotifyGroups()
    {
        OnPropertyChanged(nameof(ShowMecmFields));
        OnPropertyChanged(nameof(ShowIntuneFields));
        OnPropertyChanged(nameof(ShowWsusFields));
        OnPropertyChanged(nameof(ShowNoFields));
    }

    partial void OnHasStoredIntuneSecretChanged(bool value) => OnPropertyChanged(nameof(IntuneSecretHint));

    /// <summary>The port follows the SSL box until the operator types a port of their own.</summary>
    partial void OnWsusUseSslChanged(bool value)
    {
        if (!_portAuto) return;
        _settingPort = true;
        try { WsusPort = (value ? WsusSettings.SslPort : WsusSettings.HttpPort).ToString(CultureInfo.InvariantCulture); }
        finally { _settingPort = false; }
    }

    partial void OnWsusPortChanged(string value)
    {
        if (_settingPort) return;
        _portAuto = (value ?? "").Trim() is "" or "8530" or "8531";
    }

    [RelayCommand]
    private void Next() => CurrentStep = 2;

    [RelayCommand]
    private void Back() => CurrentStep = 1;

    [RelayCommand]
    private void Save()
    {
        var stored = StoredEntries();
        var s = _settingsService.Load();
        var before = s.Systems ?? new SystemsInUse();
        // Setup can open again, also before the first run is completed, and One Click runs unattended: a saved choice changes only when the
        // systems change. With no stored default, One Click uses the deployment target, so that is a saved choice too after the first run.
        var systemsChanged = (before.ConfigMgr, before.Intune, before.Wsus) != (UseConfigMgr, UseIntune, UseWsus);
        var resetDestinations = systemsChanged
                                || (s.OneClick.DefaultDestinations is null && FirstRunDecision.IsWizardDue(s.FirstRunCompleted));

        s.Systems = new SystemsInUse { ConfigMgr = UseConfigMgr, Intune = UseIntune, Wsus = UseWsus };
        if (UseConfigMgr)
        {
            s.SiteCode = SiteCode.Trim();
            s.ProviderMachine = ProviderMachine.Trim();
            s.FileShareRoot = FileShareRoot.Trim();
        }
        else
        {
            // The built-in default would otherwise persist as a site code the operator never entered.
            s.SiteCode = "";
        }

        // Every system stages installers, so the field shows, and is saved, with or without ConfigMgr.
        s.DownloadRoot = DownloadRoot.Trim();

        if (UseIntune)
        {
            s.Intune.TenantId = IntuneTenantId.Trim();
            s.Intune.ClientId = IntuneClientId.Trim();
            // The plaintext never reaches settings.json; an empty box keeps the stored secret.
            if (!string.IsNullOrEmpty(IntuneClientSecret))
            {
                s.Intune.ClientSecretProtected = IntuneSecretProtector.Protect(IntuneClientSecret);
            }
        }

        if (UseWsus)
        {
            s.Wsus.ServerName = WsusServerName.Trim();
            if (TypedPort() is { } port) s.Wsus.PortNumber = port;
            s.Wsus.UseSsl = WsusUseSsl;
        }

        // One Click runs unattended: every selected system becomes a default destination;
        // the publish buttons choose per run.
        var defaults = new DestinationSet(UseConfigMgr, UseWsus, UseIntune);
        if (resetDestinations)
        {
            s.OneClick.DefaultDestinations = defaults;
            s.Intune.DeploymentTarget = DeploymentTargets.Normalize(defaults.ToTargetName());
        }

        s.FirstRunCompleted = true;
        // An automatic save writes nothing over an unreadable file, and the wizard would show again at every launch.
        Write(() =>
        {
            if (UseConfigMgr || _settingsService.IsFileUnreadable) _settingsService.SaveOperatorEdit(s);
            else _settingsService.Save(s);
        });
        // Cleared only after the file holds the setup; a failed write keeps the typed secret for a retry.
        if (UseIntune) IntuneClientSecret = "";
        _skipWaits = false;
        // A value that was not stored stays unsaved, as on the Settings page. The others are what the file holds now.
        _opened = stored;

        _settingsViewModel.ReloadFromStore();
        _packagesViewModel.RefreshPublishActionState();
        if (resetDestinations) _packagesViewModel.AppendLog(OneClickSettingsMap.SetupCompleteLine(defaults));

        CloseRequested?.Invoke(this, true);
    }

    /// <summary>True when the window closed without a save and with "Don't show this again" checked: the setup checklist stops too.</summary>
    public bool StopsTheChecklist(bool saved) => !saved && DontShowAgain;

    /// <summary>
    /// Skip saves nothing. With "Don't show this again" checked it marks the first run as completed and stops the
    /// setup checklist. With unsaved entries the window asks first, so nothing is written until the operator discards them.
    /// </summary>
    [RelayCommand]
    private void Skip()
    {
        _skipWaits = HasUnsavedEntries;
        if (!_skipWaits) StopFirstRunWhenAsked();
        CloseRequested?.Invoke(this, false);
    }

    /// <summary>The operator discarded the entries, so the window closes: a Skip that waited for the answer takes effect.</summary>
    public void DiscardEntries()
    {
        if (_skipWaits) StopFirstRunWhenAsked();
        _skipWaits = false;
        IntuneClientSecret = "";
        MarkSaved();
    }

    /// <summary>The operator stays in the window.</summary>
    public void KeepEntries() => _skipWaits = false;

    private void StopFirstRunWhenAsked()
    {
        if (!DontShowAgain) return;
        var s = _settingsService.Load();
        s.FirstRunCompleted = true;
        Write(() =>
        {
            if (_settingsService.IsFileUnreadable) _settingsService.SaveOperatorEdit(s);
            else _settingsService.Save(s);
        });
    }

    /// <summary>Runs a settings write. A write that fails says what did not happen, and which file it is about.</summary>
    private static void Write(Action write)
    {
        try { write(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            throw new System.IO.IOException($"The settings were not saved. {ex.Message} Settings file: {SettingsService.SettingsPath}", ex);
        }
    }
}
