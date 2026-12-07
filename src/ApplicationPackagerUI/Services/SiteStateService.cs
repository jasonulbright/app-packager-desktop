using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Models;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// The state of the site and of the systems for the context strip (overhaul V1, phase 2). It reads the saved settings, the
/// Configuration Manager console and the last ConfigMgr connection test, and it raises <see cref="Changed"/> when one of them changes: after the
/// operator saves Settings, after the active site changes, and after the Packages page writes a connection test. The strip on any page
/// reads this service, never the Packages view model, so the state is the same on every page.
/// </summary>
public sealed class SiteStateService
{
    private readonly Func<AppSettings> _load;
    private readonly Func<bool> _consoleFound;
    private ConfigMgrConnectionState _connection = ConfigMgrConnectionState.Unknown;
    private string _failure = "";
    private bool _lostProof;
    private bool _permanent;
    private ContextStripState _current;
    private readonly object _gate = new();

    /// <param name="load">Reads the saved settings.</param>
    /// <param name="consoleFound">True when the Configuration Manager console is installed on this computer.</param>
    /// <param name="onSettingsSaved">Registers the handler that runs after the operator saved Settings.</param>
    /// <param name="onSiteChanged">Registers the handler that runs after the active site changed.</param>
    public SiteStateService(Func<AppSettings> load, Func<bool> consoleFound,
        Action<Action>? onSettingsSaved = null, Action<Action>? onSiteChanged = null)
    {
        _load = load;
        _consoleFound = consoleFound;
        _current = Read();
        onSettingsSaved?.Invoke(() =>
        {
            // A failure that no wait cures (no console, another site code) is tested again after a save: the setting that caused it can be fixed.
            lock (_gate)
            {
                if (_permanent) (_connection, _failure, _lostProof, _permanent) = (ConfigMgrConnectionState.Unknown, "", true, false);
            }
            Refresh();
        });
        onSiteChanged?.Invoke(() =>
        {
            // A connection test belongs to one site.
            lock (_gate) (_connection, _failure, _lostProof, _permanent) = (ConfigMgrConnectionState.Unknown, "", false, false);
            Refresh();
        });
    }

    /// <summary>The settings, the console and the connection test of the active site as the strip shows them.</summary>
    public ContextStripState Current => _current;

    public ConfigMgrConnectionState ConfigMgr => _connection;

    /// <summary>
    /// Why the last connection test failed, or why a proven connection was lost (the last query of the site failed): one line with no
    /// credential. Empty in every other state.
    /// </summary>
    public string ConfigMgrFailure => _failure;

    /// <summary>True when the state is Failed for a reason that no wait cures. A timer does not test again then; a save of the settings does.</summary>
    public bool ConfigMgrFailurePermanent => _permanent;

    /// <summary>
    /// True when a test of the connection can cure the state: it is Failed for a reason that a wait can cure, or it is "not verified" because a
    /// proven connection was lost. A "not verified" state that nothing tested yet (a new site) is not retestable: the page tests it when it loads.
    /// </summary>
    public bool ConfigMgrRetestable
    {
        get
        {
            lock (_gate)
            {
                var strip = _current.For(OneClickDestinations.ConfigMgr).State;
                return (strip == SystemState.Failed && !_permanent) || (strip == SystemState.Ready && _lostProof);
            }
        }
    }

    /// <summary>Raised after <see cref="Current"/> changed. It can run on any thread; a view marshals to its own.</summary>
    public event Action? Changed;

    /// <summary>
    /// Raised each time the connection is set to Connected, by any route: the test of the page, a test of the reconnector, the query of a run
    /// that proves the site. The one place that learns that the site answered; the log throttle resets its failures here. It can run on any thread.
    /// </summary>
    public event Action? ConfigMgrConnected;

    /// <summary>
    /// The connection test writes its result here, and so does a query of a run that could not reach the site. <paramref name="failure"/> is the
    /// reason of a failed test; it is cleaned of a credential. Unknown with a reason means that a proven connection was lost, and the state is
    /// retestable. <paramref name="permanent"/> marks a failure that no wait cures.
    /// </summary>
    public void SetConfigMgrConnection(ConfigMgrConnectionState connection, string failure = "", bool permanent = false)
    {
        var reason = connection is ConfigMgrConnectionState.Failed or ConfigMgrConnectionState.Unknown ? SiteQueryFailure.Safe(failure) : "";
        var lost = connection == ConfigMgrConnectionState.Unknown && reason.Length > 0;
        var never = connection == ConfigMgrConnectionState.Failed && permanent;
        bool changed;
        lock (_gate)
        {
            changed = !(_connection == connection && _failure == reason && _lostProof == lost && _permanent == never);
            if (changed) (_connection, _failure, _lostProof, _permanent) = (connection, reason, lost, never);
        }
        // Every set to Connected tells the listeners, a repeat of it included: the site answered. It runs before Changed, so a handler of Changed
        // that logs sees the reset.
        if (connection == ConfigMgrConnectionState.Connected) ConfigMgrConnected?.Invoke();
        if (changed) Refresh();
    }

    /// <summary>
    /// Reads the settings again. A change of the state raises <see cref="Changed"/>. A new site code or a new host drops the result of the last
    /// connection test: that test was of the old host.
    /// </summary>
    public void Refresh()
    {
        bool changed;
        lock (_gate)
        {
            var next = Read();
            if (next.SiteCode != _current.SiteCode || next.Host != _current.Host)
            {
                (_connection, _failure, _lostProof, _permanent) = (ConfigMgrConnectionState.Unknown, "", false, false);
                next = Read();
            }
            changed = !Same(next, _current);
            if (changed) _current = next;
        }
        // The handlers run outside the lock: a view may read Current from one of them.
        if (changed) Changed?.Invoke();
    }

    private static bool Same(ContextStripState a, ContextStripState b) =>
        a.SiteCode == b.SiteCode && a.Host == b.Host && a.Systems.SequenceEqual(b.Systems);

    private ContextStripState Read()
    {
        var settings = _load();
        var readiness = new PublishReadiness(
            settings.Systems ?? new SystemsInUse(), _consoleFound(),
            settings.SiteCode, settings.FileShareRoot,
            settings.Intune.TenantId, settings.Intune.ClientId, !string.IsNullOrWhiteSpace(settings.Intune.ClientSecretProtected),
            settings.Wsus.ServerName);
        return ContextStripState.From(readiness, _connection, settings.SiteCode, settings.ProviderMachine, _failure);
    }
}
