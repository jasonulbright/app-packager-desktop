using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Models;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// The state of the site and of the systems for the context strip (overhaul V1, phase 2). It reads the saved settings, the
/// ConfigMgr console and the last ConfigMgr connection test, and it raises <see cref="Changed"/> when one of them changes: after the
/// operator saves Settings, after the active site changes, and after the Packages page writes a connection test. The strip on any page
/// reads this service, never the Packages view model, so the state is the same on every page.
/// </summary>
public sealed class SiteStateService
{
    private readonly Func<AppSettings> _load;
    private readonly Func<bool> _consoleFound;
    private ConfigMgrConnectionState _connection = ConfigMgrConnectionState.Unknown;
    private string _failure = "";
    private ContextStripState _current;
    private readonly object _gate = new();

    /// <param name="load">Reads the saved settings.</param>
    /// <param name="consoleFound">True when the ConfigMgr console is installed on this computer.</param>
    /// <param name="onSettingsSaved">Registers the handler that runs after the operator saved Settings.</param>
    /// <param name="onSiteChanged">Registers the handler that runs after the active site changed.</param>
    public SiteStateService(Func<AppSettings> load, Func<bool> consoleFound,
        Action<Action>? onSettingsSaved = null, Action<Action>? onSiteChanged = null)
    {
        _load = load;
        _consoleFound = consoleFound;
        _current = Read();
        onSettingsSaved?.Invoke(Refresh);
        onSiteChanged?.Invoke(() =>
        {
            // A connection test belongs to one site.
            lock (_gate) (_connection, _failure) = (ConfigMgrConnectionState.Unknown, "");
            Refresh();
        });
    }

    /// <summary>The settings, the console and the connection test of the active site as the strip shows them.</summary>
    public ContextStripState Current => _current;

    public ConfigMgrConnectionState ConfigMgr => _connection;

    /// <summary>Why the last connection test failed, in one line with no credential; empty unless the state is Failed.</summary>
    public string ConfigMgrFailure => _failure;

    /// <summary>Raised after <see cref="Current"/> changed. It can run on any thread; a view marshals to its own.</summary>
    public event Action? Changed;

    /// <summary>
    /// The connection test writes its result here, and so does a query of a run that could not reach the site. <paramref name="failure"/> is the
    /// reason of a failed test; it is cleaned of a credential and kept only with the Failed state.
    /// </summary>
    public void SetConfigMgrConnection(ConfigMgrConnectionState connection, string failure = "")
    {
        var reason = connection == ConfigMgrConnectionState.Failed ? SiteQueryFailure.Safe(failure) : "";
        lock (_gate)
        {
            if (_connection == connection && _failure == reason) return;
            (_connection, _failure) = (connection, reason);
        }
        Refresh();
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
                (_connection, _failure) = (ConfigMgrConnectionState.Unknown, "");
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
