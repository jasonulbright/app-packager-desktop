using System.Net.NetworkInformation;
using System.Windows.Threading;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerUI.Services;

/// <summary>
/// Q-223: tests the ConfigMgr connection again. A short network loss left the status of the context strip on "connection failed", or on
/// "not verified" after a run query lost the connection, until the operator saved the site again, because only a new test cleared it and
/// nothing started one. This service starts the test
/// <list type="bullet">
/// <item>when the operator selects the test button of the strip (<see cref="TestNowAsync"/>);</item>
/// <item>by itself while the state is retestable (<see cref="SiteStateService.ConfigMgrRetestable"/>), after 30 seconds, then 1, 2, 5 and 10 minutes,
/// and every 10 minutes after that (<see cref="Tick"/>); only a test that the timer started spends the backoff;</item>
/// <item>once when the window is activated or the network comes back (<see cref="Nudge"/>), and not more often than the wait of the failures so far (30 seconds at least).</item>
/// </list>
/// It never starts a test while another one runs, here or in the Packages page (the state reads Testing), and it stops when the state is
/// not retestable, when ConfigMgr is not in use or not configured, and after a failure that no wait cures until the settings change. A test
/// that does not return within the time limit is released and reads Failed. The test and the clock are injected: the test writes its result to
/// <see cref="SiteStateService"/>, so a test of this class needs no site and no wait. The service never blocks the thread of the caller.
/// </summary>
public sealed class ConfigMgrReconnector : IDisposable
{
    /// <summary>
    /// Not more often than this after the last start, whatever asks in the background. A window that becomes active again after each modal
    /// dialog must not start a query every few seconds during an outage, so the gap of a nudge is the backoff of the failures so far
    /// (<see cref="DelayAfter"/>), at least this long.
    /// </summary>
    public static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(30);

    /// <summary>The time limit of one test. The query of the site has its own limit of 60 seconds; this one frees the service when nothing returns.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);

    /// <summary>The timer does not start a test less than this after another start (a nudge that ended just before the due time).</summary>
    private static readonly TimeSpan TimerGap = TimeSpan.FromSeconds(10);

    /// <summary>How often <see cref="Start"/> looks at the clock.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan[] Backoff =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)];

    private readonly SiteStateService _state;
    private readonly Func<bool, Task> _runTest;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _timeout;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly object _gate = new();
    private bool _running;
    private bool _armed;
    private int _failures;
    private DateTimeOffset? _next;
    private DateTimeOffset? _lastStart;
    private DateTimeOffset? _lastEnd;
    private Task? _current;
    private int _testNumber;
    private int _currentNumber;
    private bool _currentBackground;
    // A network nudge arrived while a test ran: the test that ends then must not push the next one past one minimum gap (Finished).
    // The number of the test that a network nudge found running (0 for none). A newer test has its own number, so the flag of the old one does not touch it.
    private int _networkSeenDuring;
    private readonly FailureLogThrottle _logThrottle = new();

    /// <summary>Test seam: called after a test ended and before the plan for the next one is made.</summary>
    internal Action<int>? EndedHook { get; set; }
    private readonly Action<string>? _log;
    private Timer? _timer;
    private bool _networkHooked;
    private bool _disposed;

    /// <param name="state">The shared state; the test writes its result there.</param>
    /// <param name="runTest">
    /// Runs one connection test of the saved site and writes the result to <paramref name="state"/>. Its argument is true for a test that nobody
    /// asked for (the timer, the window, the network): that test publishes no Testing state, shows no notice and writes no line for a failure.
    /// </param>
    /// <param name="clock">The time; a test replaces it.</param>
    /// <param name="testTimeout">The time limit of one test; <see cref="DefaultTimeout"/> when null.</param>
    /// <param name="delay">The wait of the time limit; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> when null. A test replaces it.</param>
    /// <param name="log">
    /// Writes a line to the log of the app when a test ends with an error or runs past its time limit. The line holds the number and the kind of
    /// the test, the site, the host, the stable code and the type of the exception, and the sentence of the vocabulary: never the message of the
    /// exception (<see cref="SiteQueryFailure.Describe"/>).
    /// </param>
    public ConfigMgrReconnector(SiteStateService state, Func<bool, Task> runTest, Func<DateTimeOffset>? clock = null, TimeSpan? testTimeout = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null, Action<string>? log = null)
    {
        _log = log;
        _delay = delay ?? Task.Delay;
        _state = state;
        _runTest = runTest;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _timeout = testTimeout ?? DefaultTimeout;
        _state.Changed += OnStateChanged;
        OnStateChanged();
    }

    /// <summary>
    /// Makes a test function that runs on the dispatcher of the window: the test changes properties that views read. With no dispatcher, or one that
    /// has shut down, the call ends at once and runs nothing.
    /// </summary>
    public static Func<bool, Task> ThroughDispatcher(Func<Dispatcher?> dispatcher, Func<bool, Task> test) => background =>
    {
        var target = dispatcher();
        if (target is null || target.HasShutdownStarted || target.HasShutdownFinished) return Task.CompletedTask;
        return target.InvokeAsync(() => test(background)).Task.Unwrap();
    };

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
    /// The operator selected the test button: tests now, also when the state is Connected. When a test of this service runs already, the press
    /// waits for that test instead of starting a second one. The result is true when a test ran or was joined, and false when nothing could
    /// be tested (a test of another part runs, ConfigMgr is off or not configured): the caller says nothing then. An error of the test ends as Failed.
    /// </summary>
    public async Task<bool> TestNowAsync() => await RunTestNowAsync().ConfigureAwait(false) > 0;

    /// <summary>
    /// <see cref="TestNowAsync"/> with the number of the test that ran or was joined, so that two presses of one test can be told from two tests.
    /// The result is 0 when nothing could be tested.
    /// </summary>
    /// <param name="started">Called at once, before any wait, with the number of the test that this press starts or joins. The caller knows then which test its press belongs to.</param>
    public async Task<int> RunTestNowAsync(Action<int>? started = null)
    {
        Task? joined;
        int joinedNumber;
        bool joinedBackground;
        lock (_gate)
        {
            joined = !_disposed && _running ? _current : null;
            joinedNumber = _currentNumber;
            joinedBackground = _currentBackground;
        }
        if (joined is not null)
        {
            started?.Invoke(joinedNumber);
            // A test that nobody asked for runs. The page takes it over: it shows Testing, writes the log line and the notice, and waits for the
            // running test without a second query.
            // A test that the operator started needs no takeover: the press only waits for it, and no second call of the test is made.
            Task takeover;
            if (!joinedBackground) takeover = Task.CompletedTask;
            else
                try { takeover = _runTest(false); }
                catch (Exception ex) { takeover = Task.FromException(ex); }
            try { await Task.WhenAll(joined, takeover).ConfigureAwait(false); }
            catch (Exception) { /* A failed test is in the state; the press has no more to say. */ }
            return joinedNumber;
        }
        var task = StartTest(background: false, byTimer: false, gap: null, network: false, number: out var number);
        if (task is null) return 0;
        started?.Invoke(number);
        await task.ConfigureAwait(false);
        return number;
    }

    /// <summary>The timer asks. Starts a test when the state is retestable and the planned time has come. Returns the test, or null when none started.</summary>
    public Task? Tick()
    {
        lock (_gate)
        {
            if (_next is not { } due || _clock() < due) return null;
        }
        return StartTest(background: true, byTimer: true);
    }

    /// <summary>
    /// The window was activated or the network came back. Starts one test when the state is retestable, without waiting for the planned time,
    /// unless a test started less than the wait of the failures so far ago (<see cref="DelayAfter"/>, at least <see cref="MinimumGap"/>). Returns the test, or null when none started.
    /// </summary>
    public Task? Nudge() => StartTest(background: true, byTimer: false);

    /// <summary>
    /// The network came back. The wait here is the <see cref="MinimumGap"/> only: a network that returns after an outage is news that the failures
    /// so far did not know, so the backoff of the timer does not hold it back.
    /// </summary>
    /// <remarks>
    /// A network nudge that no test answers (a test runs, or one started or ended less than <see cref="MinimumGap"/> ago) and a network test that
    /// fails leave the next test no later than one <see cref="MinimumGap"/> from now: the return of the network is not lost behind a long wait.
    /// A test starts at least one <see cref="MinimumGap"/> after the end of the last one, however long that test took, so a network that
    /// flaps does not keep a test running.
    /// </remarks>
    public Task? NudgeAfterNetworkChange()
    {
        var task = StartTest(background: true, byTimer: false, gap: MinimumGap, network: true);
        if (task is null)
            lock (_gate)
            {
                PlanSoon();
                // A test runs now: when it ends and the timer started it, its own plan (the backoff) must not take this one away.
                if (_running) _networkSeenDuring = _currentNumber;
            }
        return task;
    }

    // The next test comes no later than one minimum gap from now. The plan only moves earlier: a plan that is due sooner stays. Called with the gate held.
    private void PlanSoon()
    {
        if (_disposed || !_state.ConfigMgrRetestable || !_armed) return;
        var soon = _clock() + MinimumGap;
        if (_next is not { } due || soon < due) _next = soon;
    }

    private Task? StartTest(bool background, bool byTimer, TimeSpan? gap = null, bool network = false) => StartTest(background, byTimer, gap, network, out _);

    private Task? StartTest(bool background, bool byTimer, TimeSpan? gap, bool network, out int number)
    {
        number = 0;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_disposed || _running) return null;
            var now = _clock();
            // A nudge waits as long as the backoff of the failures so far says; the timer has its own due time.
            if (background && !byTimer && _lastStart is { } last && now - last < (gap ?? DelayAfter(_failures))) return null;
            // A test that took long does not leave room for the next one at once: the gap counts from its end too, also for the timer.
            if (background && _lastEnd is { } ended && now - ended < MinimumGap) return null;
            if (background && byTimer && _lastStart is { } started && now - started < TimerGap) return null;
            // A test of the Packages page, or of the checklist, runs: its result comes by the state, and a second one would double the query.
            if (_state.ConfigMgr == ConfigMgrConnectionState.Testing) return null;
            var current = _state.Current.For(OneClickDestinations.ConfigMgr).State;
            // The operator can test only a system that is in use and configured; the strip shows no button for the others.
            if (current is SystemState.Off or SystemState.NotConfigured) return null;
            if (background && !_state.ConfigMgrRetestable) return null;
            // The running flag and the running test change in one step: a press between them would see no test, or the last one.
            _running = true;
            _lastStart = now;
            _current = done.Task;
            number = _currentNumber = ++_testNumber;
            _currentBackground = background;
        }
        return RunAsync(background, byTimer, network, done, number);
    }

    private async Task RunAsync(bool background, bool byTimer, bool network, TaskCompletionSource done, int number)
    {
        // The task that a press joined is completed whatever happens below, also when a handler of the state throws.
        try
        {
            try
            {
                var test = _runTest(background);
                // The watchdog is canceled when the test wins, so no timer stays behind.
                using var stop = new CancellationTokenSource();
                var watchdog = _delay(_timeout, stop.Token);
                if (await Task.WhenAny(test, watchdog).ConfigureAwait(false) == test)
                {
                    stop.Cancel();
                    await test.ConfigureAwait(false);
                }
                else
                {
                    // Nothing returned (a hung query, a dispatcher that is gone). The service is released; a late result still writes its state.
                    _ = test.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    if (_state.ConfigMgr != ConfigMgrConnectionState.Connected)
                    {
                        _state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, SiteQueryFailure.TestTimeout);
                        Log(number, background, null, SiteQueryFailure.TestTimeout);
                    }
                }
            }
            catch (Exception ex)
            {
                try
                {
                    // The message can name the account or repeat a value that was sent. Only the sentence of the vocabulary goes to the state,
                    // and the log gets the code and the type of the exception, not the message.
                    _state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, SiteQueryFailure.Words(ex.Message));
                    Log(number, background, ex, null);
                }
                catch (Exception)
                {
                    // A handler of the state threw. The test is over all the same.
                }
            }
            finally
            {
                lock (_gate)
                {
                    _running = false;
                    _current = null;
                    _lastEnd = _clock();
                }
            }
            EndedHook?.Invoke(number);
            Finished(byTimer, network, number);
        }
        finally { done.TrySetResult(); }
    }

    private void Log(int number, bool background, Exception? exception, string? reason)
    {
        if (_log is null) return;
        try
        {
            var current = _state.Current;
            // A failure that repeats (the same code of the same site) writes one line, not one for every test.
            var repeated = !_logThrottle.ShouldWrite($"{current.SiteCode}|{SiteQueryFailure.Code(reason ?? exception?.Message)}|{exception?.GetType().Name}", _clock());
            if (background && repeated) return;
            _log($"ConfigMgr: A connection test ended with an error ({(background ? "background" : "operator")} test {number} of the strip, {SiteQueryFailure.Place(current.SiteCode, current.Host)}). {SiteQueryFailure.Describe(reason, exception)}");
        }
        catch (Exception)
        {
            // A log that fails must not change the end of the test.
        }
    }

    private void Finished(bool byTimer, bool network, int number)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_state.ConfigMgrRetestable)
            {
                // Only a test that the timer started spends the backoff and moves the due time. A nudge or a press leaves the timer as it was:
                // an outage with many window activations does not push the next test away.
                var first = !_armed;
                _armed = true;
                if (byTimer) _failures++;
                if (byTimer || first || _next is null) _next = _clock() + DelayAfter(_failures);
                // A test that the network started and that failed: the next one comes soon, not after the long wait.
                if (network || _networkSeenDuring == number) PlanSoon();
            }
            else if (_state.ConfigMgr != ConfigMgrConnectionState.Testing)
            {
                (_armed, _failures, _next) = (false, 0, null);
            }
            if (_networkSeenDuring == number) _networkSeenDuring = 0;
        }
    }

    private void OnStateChanged()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_state.ConfigMgrRetestable)
            {
                // A state that nobody here tested (the Packages page, a query of a run): the first retest comes after the shortest wait.
                if (_armed) return;
                (_armed, _failures, _next) = (true, 0, _clock() + DelayAfter(0));
            }
            else if (_state.ConfigMgr != ConfigMgrConnectionState.Testing)
            {
                // Connected, not tested yet (a new site code or host), a failure that no wait cures, or off: nothing to retest.
                (_armed, _failures, _next) = (false, 0, null);
            }
        }
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) NudgeAfterNetworkChange();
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
