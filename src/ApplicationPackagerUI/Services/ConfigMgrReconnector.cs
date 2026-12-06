using System.Net.NetworkInformation;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// Q-223: tests the ConfigMgr connection again. A short network loss left the status of the context strip on "connection failed" until the
/// operator saved the site again, because only a new test cleared it and nothing started one. This service starts the test
/// <list type="bullet">
/// <item>when the operator selects the status of the strip (<see cref="TestNowAsync"/>);</item>
/// <item>by itself while the state is Failed, after 30 seconds, then 1, 2, 5 and 10 minutes, and every 10 minutes after that (<see cref="Tick"/>);</item>
/// <item>once when the window is activated or the network comes back (<see cref="Nudge"/>), and not more often than every 10 seconds.</item>
/// </list>
/// It never starts a test while another one runs, here or in the Packages page (the state reads Testing), and it stops when the state is
/// not Failed or the site settings are not set. The test itself and the clock are injected: the test writes its result to
/// <see cref="SiteStateService"/>, so a test of this class needs no site and no wait. The service never blocks the thread of the caller:
/// the test is the awaited task of the injected function.
/// </summary>
public sealed class ConfigMgrReconnector : IDisposable
{
    /// <summary>Not more often than this after the last start, whatever asks.</summary>
    public static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(10);

    /// <summary>How often <see cref="Start"/> looks at the clock.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan[] Backoff =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)];

    private readonly SiteStateService _state;
    private readonly Func<bool, Task> _runTest;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private bool _running;
    private bool _failedSeen;
    private int _failures;
    private DateTimeOffset? _next;
    private DateTimeOffset? _lastStart;
    private Timer? _timer;
    private bool _networkHooked;
    private bool _disposed;

    /// <param name="state">The shared state; the test writes its result there.</param>
    /// <param name="runTest">
    /// Runs one connection test of the saved site and writes Testing, then Connected or Failed to <paramref name="state"/>. Its argument is true
    /// for a test that nobody asked for (the timer, the window, the network): that test shows no notice and writes no line for a failure.
    /// </param>
    /// <param name="clock">The time; a test replaces it.</param>
    public ConfigMgrReconnector(SiteStateService state, Func<bool, Task> runTest, Func<DateTimeOffset>? clock = null)
    {
        _state = state;
        _runTest = runTest;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _state.Changed += OnStateChanged;
        OnStateChanged();
    }

    /// <summary>The wait after the given number of failed tests: 30 seconds, 1, 2, 5, then 10 minutes.</summary>
    public static TimeSpan DelayAfter(int failures) => Backoff[Math.Clamp(failures, 0, Backoff.Length - 1)];

    /// <summary>True while a test that this service started runs.</summary>
    public bool IsTesting
    {
        get { lock (_gate) return _running; }
    }

    /// <summary>When the next background test is due; null when none is planned.</summary>
    public DateTimeOffset? NextAttempt
    {
        get { lock (_gate) return _next; }
    }

    /// <summary>Starts the timer and the network hook of the running app. A test of this class calls <see cref="Tick"/> itself.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null) return;
            _timer = new Timer(_ => Tick(), null, PollInterval, PollInterval);
        }
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        _networkHooked = true;
    }

    /// <summary>
    /// The operator selected the status: tests now, also when the state is Connected. Nothing starts when a test runs already; the returned
    /// task then ends at once. An error of the test ends as Failed.
    /// </summary>
    public Task TestNowAsync() => StartTest(background: false) ?? Task.CompletedTask;

    /// <summary>The timer asks. Starts a test when the state is Failed and the planned time has come. Returns the test, or null when none started.</summary>
    public Task? Tick()
    {
        lock (_gate)
        {
            if (_next is not { } due || _clock() < due) return null;
        }
        return StartTest(background: true);
    }

    /// <summary>
    /// The window was activated or the network came back. Starts one test when the state is Failed, without waiting for the planned time,
    /// unless a test started less than <see cref="MinimumGap"/> ago. Returns the test, or null when none started.
    /// </summary>
    public Task? Nudge() => StartTest(background: true);

    private Task? StartTest(bool background)
    {
        lock (_gate)
        {
            if (_disposed || _running) return null;
            var now = _clock();
            if (background && _lastStart is { } last && now - last < MinimumGap) return null;
            var current = _state.Current.For(OneClickDestinations.ConfigMgr).State;
            // A test of the Packages page, or of the checklist, runs: its result comes by the state, and a second one would double the query.
            if (_state.ConfigMgr == ConfigMgrConnectionState.Testing) return null;
            if (background && current != SystemState.Failed) return null;
            // The operator can test only a system that is in use and configured; the strip shows no control for the others.
            if (current is SystemState.Off or SystemState.NotConfigured) return null;
            _running = true;
            _lastStart = now;
        }
        return RunAsync(background);
    }

    private async Task RunAsync(bool background)
    {
        try
        {
            await _runTest(background).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The provider can name the account or repeat a value that was sent; SetConfigMgrConnection cleans the text.
            _state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, ex.Message);
        }
        finally
        {
            lock (_gate) _running = false;
        }
        Finished();
    }

    private void Finished()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_state.ConfigMgr == ConfigMgrConnectionState.Failed && _state.Current.For(OneClickDestinations.ConfigMgr).State == SystemState.Failed)
            {
                _failedSeen = true;
                _failures++;
                _next = _clock() + DelayAfter(_failures);
            }
            else if (_state.ConfigMgr != ConfigMgrConnectionState.Testing)
            {
                (_failedSeen, _failures, _next) = (false, 0, null);
            }
        }
    }

    private void OnStateChanged()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var failed = _state.ConfigMgr == ConfigMgrConnectionState.Failed
                && _state.Current.For(OneClickDestinations.ConfigMgr).State == SystemState.Failed;
            if (failed)
            {
                // A Failed that nobody here tested (the Packages page, a query of a run): the first retry comes after the shortest wait.
                if (_failedSeen) return;
                (_failedSeen, _failures, _next) = (true, 0, _clock() + DelayAfter(0));
            }
            else if (_state.ConfigMgr != ConfigMgrConnectionState.Testing)
            {
                // Connected, not tested yet (a new site code or host), or off: nothing to retry.
                (_failedSeen, _failures, _next) = (false, 0, null);
            }
        }
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) Nudge();
    }

    public void Dispose()
    {
        Timer? timer;
        lock (_gate)
        {
            _disposed = true;
            timer = _timer;
            _timer = null;
        }
        timer?.Dispose();
        _state.Changed -= OnStateChanged;
        if (_networkHooked) NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
    }
}
