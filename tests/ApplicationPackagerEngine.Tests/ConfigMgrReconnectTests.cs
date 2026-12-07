using ApplicationPackagerEngine.Models;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-223: a short network loss left the ConfigMgr status on "connection failed" with no control that tests again. The state machine
/// (<see cref="ConfigMgrReconnector"/>) tests again from the status, by itself with a backoff, and after a window activation or a network
/// change. The clock and the test are injected, so no test waits and no test reaches a site.
/// </summary>
public sealed class ConfigMgrReconnectTests
{
    private sealed class Harness
    {
        public AppSettings Settings = new()
        {
            SiteCode = "MCM", ProviderMachine = "cm01.contoso.com", FileShareRoot = "\\\\cm01\\share",
            Systems = new SystemsInUse { ConfigMgr = true, Intune = false, Wsus = false }
        };
        public Action? Saved;
        public readonly SiteStateService State;
        public readonly ConfigMgrReconnector Reconnector;
        public DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        public List<bool> Background = [];
        public int Runs;
        public int Running;
        public int MaxRunning;
        public List<ConfigMgrConnectionState> Outcomes = [];
        public Func<Task>? Body;
        public Action? Enter;
        public List<bool> Asked = [];

        public Harness(ConfigMgrConnectionState first = ConfigMgrConnectionState.Failed, TimeSpan? timeout = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
        {
            State = new SiteStateService(() => Settings, () => true, handler => Saved = handler);
            Reconnector = new ConfigMgrReconnector(State, RunAsync, () => Now, timeout, delay);
            if (first != ConfigMgrConnectionState.Unknown) State.SetConfigMgrConnection(first, first == ConfigMgrConnectionState.Failed ? "The site did not answer." : "");
        }

        private async Task RunAsync(bool background)
        {
            // Every call of the service is noted. A call while a test runs is answered as the page answers it: it takes the running test over and
            // asks the site nothing.
            Asked.Add(background);
            if (Running > 0 && Reconnector.IsTesting)
            {
                if (Body is not null) await Body();
                return;
            }
            Runs++;
            Background.Add(background);
            MaxRunning = Math.Max(MaxRunning, ++Running);
            var enter = Enter;
            Enter = null;
            enter?.Invoke();
            try
            {
                State.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
                if (Body is not null) await Body();
                var outcome = Outcomes.Count > 0 ? Outcomes[Math.Min(Runs - 1, Outcomes.Count - 1)] : ConfigMgrConnectionState.Connected;
                State.SetConfigMgrConnection(outcome, outcome == ConfigMgrConnectionState.Failed ? "The site did not answer." : "");
            }
            finally { Running--; }
        }

        public void Advance(TimeSpan by) => Now += by;
    }

    [Fact]
    public void ATestFromTheStatusGoesFailedToTestingToConnected()
    {
        var h = new Harness();
        var seen = new List<ConfigMgrConnectionState>();
        h.State.Changed += () => seen.Add(h.State.ConfigMgr);
        h.Outcomes = [ConfigMgrConnectionState.Connected];

        h.Reconnector.TestNowAsync().GetAwaiter().GetResult();

        Assert.Equal([ConfigMgrConnectionState.Testing, ConfigMgrConnectionState.Connected], seen);
        Assert.Equal(1, h.Runs);
        Assert.Equal([false], h.Background);
        Assert.Equal(SystemState.Connected, h.State.Current.For("ConfigMgr").State);
    }

    [Fact]
    public void AFailureStaysFailedAndSchedulesTheNextTestWithABackoff()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed];
        var waits = new List<TimeSpan>();

        // The first test after the first Failed waits 30 seconds, and every failure doubles the wait up to a limit.
        Assert.Null(h.Reconnector.Tick());
        for (var i = 0; i < 7; i++)
        {
            var due = h.Reconnector.NextAttempt!.Value;
            waits.Add(due - h.Now);
            h.Now = due - TimeSpan.FromSeconds(1);
            Assert.Null(h.Reconnector.Tick());
            h.Now = due;
            var task = h.Reconnector.Tick();
            Assert.NotNull(task);
            task!.GetAwaiter().GetResult();
        }

        Assert.Equal([30, 60, 120, 300, 600, 600, 600], waits.Select(w => (int)w.TotalSeconds));
        Assert.Equal(7, h.Runs);
        Assert.Equal(ConfigMgrConnectionState.Failed, h.State.ConfigMgr);
    }

    [Fact]
    public void ABackgroundTestThatSucceedsTurnsTheStatusConnectedAndStopsTheRetries()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed, ConfigMgrConnectionState.Connected];

        h.Advance(TimeSpan.FromSeconds(30));
        h.Reconnector.Tick()!.GetAwaiter().GetResult();
        Assert.Equal(ConfigMgrConnectionState.Failed, h.State.ConfigMgr);
        h.Advance(TimeSpan.FromSeconds(60));
        h.Reconnector.Tick()!.GetAwaiter().GetResult();

        Assert.Equal(ConfigMgrConnectionState.Connected, h.State.ConfigMgr);
        Assert.Null(h.Reconnector.NextAttempt);
        h.Advance(TimeSpan.FromHours(3));
        Assert.Null(h.Reconnector.Tick());
        Assert.Null(h.Reconnector.Nudge());
        Assert.Equal(2, h.Runs);
    }

    [Fact]
    public void AFailedStateThatAnotherPartSetsIsRetriedToo()
    {
        // The Packages page sets Failed after a query of a run; nothing there clears it.
        var h = new Harness(ConfigMgrConnectionState.Connected);
        Assert.Null(h.Reconnector.Tick());
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
        Assert.NotNull(h.Reconnector.NextAttempt);

        h.Advance(TimeSpan.FromSeconds(31));
        h.Reconnector.Tick()!.GetAwaiter().GetResult();

        Assert.Equal(ConfigMgrConnectionState.Connected, h.State.ConfigMgr);
    }

    [Fact]
    public void NoSecondTestStartsWhileOneRuns()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;

        var first = h.Reconnector.TestNowAsync();
        Assert.True(h.Reconnector.IsTesting);
        var second = h.Reconnector.TestNowAsync();
        h.Advance(TimeSpan.FromHours(1));
        Assert.Null(h.Reconnector.Tick());
        Assert.Null(h.Reconnector.Nudge());
        Assert.Equal(1, h.Runs);

        gate.SetResult();
        first.GetAwaiter().GetResult();
        second.GetAwaiter().GetResult();
        Assert.False(h.Reconnector.IsTesting);
        Assert.Equal(1, h.MaxRunning);
        Assert.Equal(1, h.Runs);
    }

    [Fact]
    public void ATestThatAnotherPartRunsBlocksTheBackgroundTest()
    {
        var h = new Harness();
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);
        h.Advance(TimeSpan.FromHours(1));
        Assert.Null(h.Reconnector.Tick());
        Assert.Null(h.Reconnector.Nudge());
        Assert.Equal(0, h.Runs);
    }

    [Fact]
    public void ANewSiteCodeResetsTheRetriesAndTheBackoff()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed];
        for (var i = 0; i < 3; i++)
        {
            h.Now = h.Reconnector.NextAttempt!.Value;
            h.Reconnector.Tick()!.GetAwaiter().GetResult();
        }
        Assert.Equal(TimeSpan.FromSeconds(300), h.Reconnector.NextAttempt!.Value - h.Now);

        h.Settings = new AppSettings
        {
            SiteCode = "PS1", ProviderMachine = "ps1.contoso.com", FileShareRoot = "\\\\ps1\\share",
            Systems = new SystemsInUse { ConfigMgr = true }
        };
        h.Saved!();

        // The test of the old site proves nothing of the new one, and nothing tests it until it fails.
        Assert.Equal(ConfigMgrConnectionState.Unknown, h.State.ConfigMgr);
        Assert.Null(h.Reconnector.NextAttempt);
        h.Advance(TimeSpan.FromHours(1));
        Assert.Null(h.Reconnector.Tick());

        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
        Assert.Equal(TimeSpan.FromSeconds(30), h.Reconnector.NextAttempt!.Value - h.Now);
    }

    [Fact]
    public void NothingTestsWhenTheSiteSettingsAreNotSet()
    {
        var h = new Harness();
        h.Settings = new AppSettings { SiteCode = "", ProviderMachine = "", Systems = new SystemsInUse { ConfigMgr = true } };
        h.Saved!();
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");

        Assert.Equal(SystemState.NotConfigured, h.State.Current.For("ConfigMgr").State);
        h.Advance(TimeSpan.FromHours(1));
        Assert.Null(h.Reconnector.Tick());
        Assert.Null(h.Reconnector.Nudge());
        Assert.Equal(0, h.Runs);
    }

    [Fact]
    public void AWindowActivationOrANetworkChangeTestsOnceAndNeverMoreOftenThanTheLimit()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed];

        h.Advance(TimeSpan.FromSeconds(5));
        h.Reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(1, h.Runs);
        Assert.Equal([true], h.Background);

        // A second nudge a moment later is dropped: the site is not asked in a burst.
        h.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(h.Reconnector.Nudge());
        Assert.Equal(1, h.Runs);

        h.Advance(TimeSpan.FromSeconds(30));
        Assert.NotNull(h.Reconnector.Nudge());
    }

    [Fact]
    public void ATestThatThrowsEndsFailedAndTheTipHoldsNoCredential()
    {
        var h = new Harness();
        h.Body = () => throw new InvalidOperationException("Access denied. password=Hunter2 for CONTOSO\\labadmin");

        h.Reconnector.TestNowAsync().GetAwaiter().GetResult();

        Assert.Equal(ConfigMgrConnectionState.Failed, h.State.ConfigMgr);
        Assert.False(h.Reconnector.IsTesting);
        Assert.DoesNotContain("Hunter2", h.State.ConfigMgrFailure);
        Assert.DoesNotContain("Hunter2", h.State.Current.For("ConfigMgr").Reason);
        Assert.NotEmpty(h.State.ConfigMgrFailure);
    }

    [Theory]
    [InlineData("Access denied. password=Hunter2 for the account", "Hunter2")]
    [InlineData("Logon failed: pwd: Hunter2; retry", "Hunter2")]
    [InlineData("Connect to https://svc:Hunter2@cm01/AdminService failed", "Hunter2")]
    [InlineData("token=abc123secret was refused", "abc123secret")]
    public void TheFailureTextMasksACredential(string reason, string secret) => Assert.DoesNotContain(secret, SiteQueryFailure.Safe(reason));

    [Fact]
    public void TheFailureTextIsOneShortLine()
    {
        var safe = SiteQueryFailure.Safe("first line\r\nsecond   line\n" + new string('x', 400));
        Assert.DoesNotContain('\n', safe);
        Assert.DoesNotContain("  ", safe);
        Assert.True(safe.Length <= 200, safe.Length.ToString());
        Assert.Equal("", SiteQueryFailure.Safe(null));
    }

    [Fact]
    public void TheFailureReasonReachesTheStatusTooltip()
    {
        var h = new Harness();
        Assert.Equal("The site did not answer.", h.State.ConfigMgrFailure);
        Assert.Equal("The site did not answer.", h.State.Current.For("ConfigMgr").Reason);

        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Connected);
        Assert.Equal("", h.State.ConfigMgrFailure);
        Assert.Equal("", h.State.Current.For("ConfigMgr").Reason);
    }

    [Fact]
    public void ADifferentReasonRaisesChangedAgain()
    {
        var h = new Harness();
        var raised = 0;
        h.State.Changed += () => raised++;
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
        Assert.Equal(0, raised);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The SMS Provider does not serve this site code.");
        Assert.Equal(1, raised);
    }

    // The strip

    private static IReadOnlyList<StripSystemItem> Strip(Harness h) => new ContextStripViewModel(h.State, h.Reconnector).Systems;

    [Fact]
    public void OnlyTheConfigMgrItemHasATestControlAndItIsOnInEveryTestableState()
    {
        foreach (var state in new[] { ConfigMgrConnectionState.Unknown, ConfigMgrConnectionState.Testing, ConfigMgrConnectionState.Connected, ConfigMgrConnectionState.Failed })
        {
            var h = new Harness(state);
            h.Settings.Systems = new SystemsInUse { ConfigMgr = true, Intune = true, Wsus = true };
            h.Saved!();
            if (state != ConfigMgrConnectionState.Unknown) h.State.SetConfigMgrConnection(state);
            var items = Strip(h);
            Assert.True(items[0].CanTest, state.ToString());
            Assert.NotNull(items[0].TestCommand);
            Assert.False(items[1].CanTest);
            Assert.False(items[2].CanTest);
        }
    }

    [Fact]
    public void NoTestControlWhenConfigMgrIsOffOrNotConfigured()
    {
        var h = new Harness(ConfigMgrConnectionState.Unknown);
        h.Settings.Systems = new SystemsInUse { ConfigMgr = false };
        h.Saved!();
        Assert.False(Strip(h)[0].CanTest);

        h.Settings = new AppSettings { SiteCode = "", Systems = new SystemsInUse { ConfigMgr = true } };
        h.Saved!();
        Assert.False(Strip(h)[0].CanTest);
    }

    [Fact]
    public void TheTestCommandRunsTheConnectionTestAndTheItemFollowsTheState()
    {
        var h = new Harness();
        var vm = new ContextStripViewModel(h.State, h.Reconnector);
        Assert.Equal("ConfigMgr connection failed", vm.Systems[0].Text);
        h.Outcomes = [ConfigMgrConnectionState.Connected];

        vm.Systems[0].TestCommand!.Execute(null);

        Assert.Equal(1, h.Runs);
        Assert.Equal("ConfigMgr connected", vm.Systems[0].Text);
    }

    [Fact]
    public void TheTipOfTheTestControlNamesTheSiteTheReasonAndIsADescriptiveSentence()
    {
        var h = new Harness();
        var failed = Strip(h)[0];
        Assert.Contains("site MCM", failed.ToolTip);
        Assert.Contains("The site did not answer.", failed.ToolTip);

        foreach (var state in new[] { ConfigMgrConnectionState.Unknown, ConfigMgrConnectionState.Testing, ConfigMgrConnectionState.Connected, ConfigMgrConnectionState.Failed })
        {
            var item = Strip(new Harness(state))[0];
            var tip = item.ToolTip;
            var words = tip.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(words.Length is >= 5 and <= 40, tip);
            Assert.StartsWith("Tests ", tip);
            Assert.DoesNotMatch(@"(?i)\b(click|log in|login|MECM|MCM connection)\b", tip);
            Assert.False(string.IsNullOrWhiteSpace(item.AutomationName));
            Assert.Equal("Test ConfigMgr connection", item.AutomationName);
        }
    }

    // Review 1, finding 1: orange is "not verified". A run query that fails with ERROR:QUERY_FAILED moves Connected to it.

    private const string QueryFailed = "The site refused or did not complete the query.";

    [Fact]
    public void ANotVerifiedStateThatFollowsAProvenOneIsRetestedByItself()
    {
        var h = new Harness(ConfigMgrConnectionState.Connected);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Unknown, QueryFailed);

        Assert.Equal(SystemState.Ready, h.State.Current.For("ConfigMgr").State);
        Assert.True(h.State.ConfigMgrRetestable);
        Assert.NotNull(h.Reconnector.NextAttempt);
        h.Advance(TimeSpan.FromSeconds(31));
        h.Reconnector.Tick()!.GetAwaiter().GetResult();

        Assert.Equal(ConfigMgrConnectionState.Connected, h.State.ConfigMgr);
        Assert.Null(h.Reconnector.NextAttempt);
        Assert.False(h.State.ConfigMgrRetestable);
    }

    [Fact]
    public void ANotVerifiedStateThatNothingTestedYetIsNotRetestedByTheTimer()
    {
        var h = new Harness(ConfigMgrConnectionState.Unknown);
        Assert.False(h.State.ConfigMgrRetestable);
        Assert.Null(h.Reconnector.NextAttempt);
        h.Advance(TimeSpan.FromHours(1));
        Assert.Null(h.Reconnector.Tick());
        Assert.Null(h.Reconnector.Nudge());
        // The operator can still test it.
        h.Reconnector.TestNowAsync().GetAwaiter().GetResult();
        Assert.Equal(1, h.Runs);
    }

    [Fact]
    public void ANotVerifiedStateAfterAProvenOneIsRetestedByANudgeAndByTheOperatorAndNamesTheReason()
    {
        var h = new Harness(ConfigMgrConnectionState.Connected);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Unknown, QueryFailed);
        var item = new ContextStripViewModel(h.State, h.Reconnector).Systems[0];
        Assert.Equal("ConfigMgr not verified", item.Text);
        Assert.True(item.CanTest);
        Assert.Contains(QueryFailed, item.ToolTip);

        h.Advance(TimeSpan.FromSeconds(11));
        h.Reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(ConfigMgrConnectionState.Connected, h.State.ConfigMgr);

        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Unknown, QueryFailed);
        h.Reconnector.TestNowAsync().GetAwaiter().GetResult();
        Assert.Equal(ConfigMgrConnectionState.Connected, h.State.ConfigMgr);
    }

    [Fact]
    public void ANewSiteDropsTheLostProofOfTheOldSite()
    {
        var h = new Harness(ConfigMgrConnectionState.Connected);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Unknown, QueryFailed);
        h.Settings = new AppSettings { SiteCode = "PS1", ProviderMachine = "ps1.contoso.com", FileShareRoot = "\\\\ps1\\share", Systems = new SystemsInUse { ConfigMgr = true } };
        h.Saved!();
        Assert.False(h.State.ConfigMgrRetestable);
        Assert.Null(h.Reconnector.NextAttempt);
    }

    // Finding 3: only a test that the timer started spends the backoff.

    [Fact]
    public void ANudgeOrAClickThatFailsDoesNotSpendTheBackoffAndDoesNotMoveTheTimer()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed];
        var due = h.Reconnector.NextAttempt!.Value;
        for (var i = 0; i < 3; i++)
        {
            h.Advance(TimeSpan.FromSeconds(31));
            h.Reconnector.Nudge()!.GetAwaiter().GetResult();
            h.Reconnector.TestNowAsync().GetAwaiter().GetResult();
        }
        Assert.Equal(6, h.Runs);
        // The timer keeps its due time (review 2, N9): nudges and presses do not push it away.
        Assert.Equal(due, h.Reconnector.NextAttempt!.Value);
        h.Advance(TimeSpan.FromSeconds(31));
        h.Reconnector.Tick()!.GetAwaiter().GetResult();
        // The first timer failure counts once: the next wait is the second step.
        Assert.Equal(TimeSpan.FromSeconds(60), h.Reconnector.NextAttempt!.Value - h.Now);
    }

    // Review 2, N9: an outage with many window activations (a modal dialog closes and the window is active again) starts a query every few seconds.

    [Fact]
    public void NudgesDuringAnOutageWaitAsLongAsTheBackoffOfTheFailuresSoFar()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed];

        h.Reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(1, h.Runs);
        for (var seconds = 10; seconds <= 20; seconds += 10)
        {
            h.Advance(TimeSpan.FromSeconds(10));
            Assert.Null(h.Reconnector.Nudge());
        }
        Assert.Equal(1, h.Runs);

        // The first wait is 30 seconds from the last start.
        h.Advance(TimeSpan.FromSeconds(10));
        h.Reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(2, h.Runs);

        // After a failure of the timer the wait of a nudge is the next step: 60 seconds.
        h.Advance(TimeSpan.FromSeconds(31));
        h.Reconnector.Tick()!.GetAwaiter().GetResult();
        Assert.Equal(3, h.Runs);
        h.Advance(TimeSpan.FromSeconds(40));
        Assert.Null(h.Reconnector.Nudge());
        h.Advance(TimeSpan.FromSeconds(21));
        Assert.NotNull(h.Reconnector.Nudge());
    }

    // Finding 4: a failure that no wait cures is not retried until the settings change.

    [Fact]
    public void AFailureThatNoWaitCuresIsNotRetriedByTheTimerOrANudgeButTheOperatorCanTest()
    {
        var h = new Harness(ConfigMgrConnectionState.Unknown);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The Configuration Manager console and its PowerShell module are not available on this computer.", permanent: true);

        Assert.True(h.State.ConfigMgrFailurePermanent);
        Assert.Null(h.Reconnector.NextAttempt);
        h.Advance(TimeSpan.FromHours(2));
        Assert.Null(h.Reconnector.Tick());
        Assert.Null(h.Reconnector.Nudge());
        Assert.Equal(0, h.Runs);
        h.Reconnector.TestNowAsync().GetAwaiter().GetResult();
        Assert.Equal(1, h.Runs);
    }

    [Fact]
    public void ASavedSettingTestsAPermanentFailureAgain()
    {
        var h = new Harness(ConfigMgrConnectionState.Unknown);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The SMS Provider does not serve this site code.", permanent: true);
        h.Saved!();

        Assert.False(h.State.ConfigMgrFailurePermanent);
        Assert.True(h.State.ConfigMgrRetestable);
        Assert.NotNull(h.Reconnector.NextAttempt);
        h.Advance(TimeSpan.FromSeconds(31));
        Assert.NotNull(h.Reconnector.Tick());
    }

    [Theory]
    [InlineData("ERROR:CM_CMDLETS_NOT_AVAILABLE", true)]
    [InlineData("ERROR:SITE_CODE_MISMATCH", true)]
    [InlineData("ERROR:SITE_DRIVE_FAILED", false)]
    [InlineData("ERROR:QUERY_FAILED", false)]
    [InlineData("query timed out after 60s", false)]
    [InlineData(null, false)]
    public void OnlyTheCodesThatNoWaitCuresArePermanent(string? reason, bool permanent) => Assert.Equal(permanent, SiteQueryFailure.IsPermanent(reason));

    // Finding 5: a test that never returns does not hold the service.

    [Fact]
    public void ATestThatNeverReturnsIsReleasedAfterTheTimeoutAndEndsFailed()
    {
        var h = new Harness(ConfigMgrConnectionState.Failed, TimeSpan.FromMilliseconds(150));
        h.Body = () => new TaskCompletionSource().Task;

        var task = h.Reconnector.TestNowAsync();
        Assert.True(h.Reconnector.IsTesting);
        Assert.True(task.Wait(TimeSpan.FromSeconds(10)), "The watchdog did not release the test.");

        Assert.False(h.Reconnector.IsTesting);
        Assert.Equal(ConfigMgrConnectionState.Failed, h.State.ConfigMgr);
        Assert.Contains("did not finish", h.State.ConfigMgrFailure);
        h.Body = null;
        // The page ends its own hung test by its limit; the model of the page forgets it.
        h.Running = 0;
        h.Reconnector.TestNowAsync().GetAwaiter().GetResult();
        Assert.Equal(2, h.Runs);
    }

    [Fact]
    public void TheDispatcherAdapterRunsTheTestOnTheDispatcherAndEndsWhenThereIsNone()
    {
        Assert.True(ConfigMgrReconnector.ThroughDispatcher(() => null, _ => throw new InvalidOperationException("ran")).Invoke(true).IsCompleted);

        var ran = new TaskCompletionSource<int>();
        System.Windows.Threading.Dispatcher? dispatcher = null;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        var uiThread = thread.ManagedThreadId;
        var adapter = ConfigMgrReconnector.ThroughDispatcher(() => dispatcher, background =>
        {
            ran.SetResult(Environment.CurrentManagedThreadId);
            return Task.CompletedTask;
        });
        Assert.True(adapter(true).Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(uiThread, ran.Task.Result);

        // A dispatcher that is gone ends the call: the task is canceled or completed, never left pending.
        dispatcher!.InvokeShutdown();
        thread.Join();
        var late = adapter(true);
        var ended = ((IAsyncResult)late).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(10));
        Assert.True(ended, "The adapter left the call pending after the dispatcher shut down.");
    }

    // Finding 7: the Settings tip keeps the old text and adds the reason.

    [Fact]
    public void TheSettingsSignalTipNamesTheStateAndTheReason()
    {
        var h = new Harness();
        var tip = ApplicationPackagerUI.ViewModels.Pages.SettingsViewModel.SignalToolTip(h.State.Current);
        Assert.Contains("Connection to Site MCM failed", tip);
        Assert.Contains("The site did not answer.", tip);

        var missing = new SiteStateService(() => h.Settings, () => false);
        Assert.Contains("ConfigMgr Console", ApplicationPackagerUI.ViewModels.Pages.SettingsViewModel.SignalToolTip(missing.Current));
    }

    // Review 2, N1: a press during a background test says the result of that test, not the old state.

    [Fact]
    public void APressDuringABackgroundTestWaitsForItAndAnnouncesItsResult()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;
        var vm = new ContextStripViewModel(h.State, h.Reconnector);
        var said = new List<string>();
        vm.Announced += said.Add;

        var background = h.Reconnector.Nudge()!;
        var press = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.Systems[0].TestCommand!).ExecuteAsync(null);
        Assert.Empty(said);
        Assert.Equal([true, false], h.Asked);

        gate.SetResult();
        background.GetAwaiter().GetResult();
        press.GetAwaiter().GetResult();

        Assert.Equal(["ConfigMgr connected."], said);
        // Review 3, D1: the press asks the page too (false), so the page takes the test over; the page answers it without a second query.
        Assert.Equal([true, false], h.Asked);
    }

    [Fact]
    public void APressThatCanTestNothingAnnouncesNothing()
    {
        var h = new Harness();
        var vm = new ContextStripViewModel(h.State, h.Reconnector);
        var said = new List<string>();
        vm.Announced += said.Add;
        // A test of another part runs: the state reads Testing and this service starts nothing.
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Testing);

        ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.Systems[0].TestCommand!).ExecuteAsync(null).GetAwaiter().GetResult();

        Assert.Empty(said);
        Assert.Equal(0, h.Runs);
    }

    // Review 2, N10: the timer of the time limit is canceled when the test ends first.

    [Fact]
    public void TheTimeLimitTimerIsCanceledWhenTheTestEndsFirst()
    {
        var tokens = new List<CancellationToken>();
        var h = new Harness(delay: (_, token) => { tokens.Add(token); return Task.Delay(Timeout.Infinite, token); });

        h.Reconnector.TestNowAsync().GetAwaiter().GetResult();

        var token = Assert.Single(tokens);
        Assert.True(token.IsCancellationRequested, "The timer of the time limit stays behind.");
    }

    // Review 2, minor: the tip of "not verified" does not use the word of the Check ConfigMgr action.

    [Fact]
    public void TheTipOfNotVerifiedNamesTheLastQueryOfTheSite()
    {
        var h = new Harness(ConfigMgrConnectionState.Connected);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Unknown, QueryFailed);
        var tip = new ContextStripViewModel(h.State, h.Reconnector).Systems[0].ToolTip;
        Assert.Contains("The last query of the site failed.", tip);
        Assert.DoesNotContain("last check", tip, StringComparison.OrdinalIgnoreCase);
    }

    // Review 3, D1: a press during a background test asks the page, so the page shows Testing, the notice and the log line.

    [Fact]
    public void APressDuringABackgroundTestAsksThePageForAnOperatorTest()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;

        var background = h.Reconnector.Nudge()!;
        var press = h.Reconnector.TestNowAsync();

        Assert.Equal([true, false], h.Asked);
        gate.SetResult();
        background.GetAwaiter().GetResult();
        Assert.True(press.GetAwaiter().GetResult());
    }

    // Review 3, D2: a press at the moment a test starts, before its task is stored, joins that test.

    [Fact]
    public void APressAtTheStartOfATestJoinsThatTest()
    {
        var h = new Harness();
        Task<bool>? press = null;
        h.Enter = () => press = h.Reconnector.TestNowAsync();

        h.Reconnector.Nudge()!.GetAwaiter().GetResult();

        Assert.NotNull(press);
        Assert.True(press!.GetAwaiter().GetResult(), "The press saw no running test, or an old one.");
    }

    [Fact]
    public void APressAfterATestStartsANewTestAndNotTheOldOne()
    {
        var h = new Harness();
        h.Reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(1, h.Runs);

        Assert.True(h.Reconnector.TestNowAsync().GetAwaiter().GetResult());

        Assert.Equal(2, h.Runs);
        Assert.Equal([true, false], h.Background);
    }

    // Review 3, D4: the return of the network is not held back by the backoff of the failures.

    [Fact]
    public void ANetworkChangeTestsAfterTheMinimumGapAlsoAfterManyFailures()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed];
        for (var i = 0; i < 5; i++)
        {
            h.Now = h.Reconnector.NextAttempt!.Value;
            h.Reconnector.Tick()!.GetAwaiter().GetResult();
        }
        Assert.Equal(TimeSpan.FromMinutes(10), ConfigMgrReconnector.DelayAfter(5));
        var runs = h.Runs;

        h.Advance(TimeSpan.FromSeconds(29));
        Assert.Null(h.Reconnector.NudgeAfterNetworkChange());
        h.Advance(TimeSpan.FromSeconds(2));
        // The window activation keeps the backoff; the network does not.
        Assert.Null(h.Reconnector.Nudge());
        var task = h.Reconnector.NudgeAfterNetworkChange();
        Assert.NotNull(task);
        task!.GetAwaiter().GetResult();
        Assert.Equal(runs + 1, h.Runs);
    }

    // Review 4, F5: the press that joined a test does not wait for ever when a handler of the state throws while the test ends.

    [Fact]
    public void APressThatJoinedATestIsReleasedWhenAHandlerOfTheStateThrows()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = async () => { await gate.Task; throw new InvalidOperationException("The test broke."); };
        var background = h.Reconnector.Nudge()!;
        var press = h.Reconnector.TestNowAsync();
        h.State.Changed += () => { if (h.State.ConfigMgr == ConfigMgrConnectionState.Failed) throw new InvalidOperationException("A handler threw."); };

        gate.SetResult();

        Assert.True(background.Wait(TimeSpan.FromSeconds(10)), "The test never ended.");
        Assert.True(press.Wait(TimeSpan.FromSeconds(10)), "The press waits for ever.");
        Assert.False(h.Reconnector.IsTesting);
    }

    // Review 4, F6: a network nudge that is held back, or whose test fails, brings the next test within one minimum gap. It never makes more than one test
    // in a minimum gap.

    private static Harness AfterFiveFailures()
    {
        var h = new Harness();
        h.Outcomes = [ConfigMgrConnectionState.Failed];
        for (var i = 0; i < 5; i++)
        {
            h.Now = h.Reconnector.NextAttempt!.Value;
            h.Reconnector.Tick()!.GetAwaiter().GetResult();
        }
        return h;
    }

    [Fact]
    public void ANetworkNudgeThatIsHeldBackPlansTheNextTestWithinOneMinimumGap()
    {
        var h = AfterFiveFailures();
        Assert.True(h.Reconnector.NextAttempt!.Value - h.Now >= TimeSpan.FromMinutes(9));
        h.Advance(TimeSpan.FromSeconds(10));

        Assert.Null(h.Reconnector.NudgeAfterNetworkChange());

        Assert.True(h.Reconnector.NextAttempt!.Value - h.Now <= ConfigMgrReconnector.MinimumGap, h.Reconnector.NextAttempt.ToString());
        h.Advance(ConfigMgrReconnector.MinimumGap);
        var runs = h.Runs;
        Assert.NotNull(h.Reconnector.Tick());
        Assert.Equal(runs + 1, h.Runs);
    }

    [Fact]
    public void ANetworkTestThatFailsPlansTheNextTestWithinOneMinimumGap()
    {
        var h = AfterFiveFailures();
        h.Advance(TimeSpan.FromSeconds(31));

        h.Reconnector.NudgeAfterNetworkChange()!.GetAwaiter().GetResult();

        Assert.Equal(ConfigMgrConnectionState.Failed, h.State.ConfigMgr);
        Assert.True(h.Reconnector.NextAttempt!.Value - h.Now <= ConfigMgrReconnector.MinimumGap, h.Reconnector.NextAttempt.ToString());
    }

    [Fact]
    public void ANetworkThatFlapsMakesOneTestInAMinimumGapAtTheMost()
    {
        var h = AfterFiveFailures();
        var runs = h.Runs;
        for (var second = 0; second < 120; second++)
        {
            h.Advance(TimeSpan.FromSeconds(1));
            h.Reconnector.NudgeAfterNetworkChange()?.GetAwaiter().GetResult();
            h.Reconnector.Tick()?.GetAwaiter().GetResult();
        }
        // 120 seconds hold four gaps of 30 seconds.
        Assert.InRange(h.Runs - runs, 1, 5);
    }

    // Review 5, N11: a test that takes long does not leave room for the next one at once. A network that flaps keeps no test running.

    [Fact]
    public void ANetworkThatFlapsStartsATestAtLeastOneMinimumGapAfterTheEndOfTheLastOne()
    {
        var h = AfterFiveFailures();
        var starts = new List<DateTimeOffset>();
        var ends = new List<DateTimeOffset>();
        h.Body = () =>
        {
            starts.Add(h.Now);
            // The test takes 60 seconds of the fake clock.
            h.Advance(TimeSpan.FromSeconds(60));
            ends.Add(h.Now);
            return Task.CompletedTask;
        };
        for (var second = 0; second < 900; second++)
        {
            h.Advance(TimeSpan.FromSeconds(1));
            h.Reconnector.NudgeAfterNetworkChange()?.GetAwaiter().GetResult();
            h.Reconnector.Tick()?.GetAwaiter().GetResult();
        }

        Assert.True(starts.Count >= 3, $"Only {starts.Count} tests ran.");
        for (var i = 1; i < starts.Count; i++)
            Assert.True(starts[i] - ends[i - 1] >= ConfigMgrReconnector.MinimumGap, $"Test {i} started {(starts[i] - ends[i - 1]).TotalSeconds:0} s after the last one ended.");
    }

    // Review 5 (A): the strip, the notice and the announcement say a sentence of a fixed vocabulary, never the text of an exception.

    [Theory]
    [InlineData(null, SiteQueryFailure.NoReason)]
    [InlineData("", SiteQueryFailure.NoReason)]
    [InlineData("ERROR:QUERY_FAILED", "The site refused or did not complete the query.")]
    [InlineData("ERROR:SITE_DRIVE_FAILED", "The site drive could not be opened. The site code or the SMS Provider in Settings may be wrong.")]
    [InlineData("ERROR:SITE_CODE_MISMATCH", "The SMS Provider does not serve this site code. The site code or the SMS Provider in Settings may be wrong.")]
    [InlineData("ERROR:CM_CMDLETS_NOT_AVAILABLE", "The Configuration Manager console and its PowerShell module are not available on this computer.")]
    [InlineData("query timed out after 90 s", SiteQueryFailure.NoAnswer)]
    [InlineData("The operation has timed out.", SiteQueryFailure.NoAnswer)]
    [InlineData("Access is denied.", "ConfigMgr denied access. Your account may lack rights for the site.")]
    [InlineData("The RPC server is unavailable.", "The SMS Provider cannot be reached. The network or the host name in Settings may be wrong.")]
    [InlineData("ERROR:QUERY_FAILED: more text with a value", "The site refused or did not complete the query.")]
    [InlineData("ERROR:SOMETHING_NEW", SiteQueryFailure.UnknownReason)]
    [InlineData("Something broke with password=Hunter2 at https://svc:Hunter2@cm01/x", SiteQueryFailure.UnknownReason)]
    public void TheUiSaysASentenceOfTheFixedVocabulary(string? reason, string expected)
    {
        Assert.Equal(expected, SiteQueryFailure.Words(reason));
        Assert.DoesNotContain("Hunter2", SiteQueryFailure.Safe(reason));
        // A sentence of the vocabulary is its own answer.
        Assert.Equal(expected, SiteQueryFailure.Words(expected));
        Assert.Equal(expected, SiteQueryFailure.Safe(expected));
    }

    [Fact]
    public void ARawExceptionTextNeverReachesTheStateOfTheStrip()
    {
        var h = new Harness(ConfigMgrConnectionState.Connected);
        h.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "Logon failed for svc with password=Hunter2 (https://svc:P@ssw0rd@cm01/x)");
        var tip = new ContextStripViewModel(h.State, h.Reconnector).Systems[0].ToolTip;

        Assert.Equal(SiteQueryFailure.UnknownReason, h.State.ConfigMgrFailure);
        Assert.Contains(SiteQueryFailure.UnknownReason, tip);
        Assert.DoesNotContain("Hunter2", tip);
        Assert.DoesNotContain("logon", tip, StringComparison.OrdinalIgnoreCase);
    }

    // Review 6 (design): the log holds no free text of a failure. A failure line holds the stable code, the type of the exception, and the sentence of
    // the vocabulary. No message, no inner message, so there is nothing to mask and nothing that a form of a secret can slip through.

    private const string Marker = "Zq7Marker";

    // Every form of a secret of reviews 1 to 6. Each text has the marker, so a test can tell that no part of the text reaches a line.
    public static TheoryData<string> Secrets() => new()
    {
        $"https://svc:Pa#ss1{Marker}@cm01/x",
        $"https://svc:pa?ss{Marker}@cm01/x",
        $"https://svc:P@ssw0rd{Marker}@cm01/x",
        $"password%3D{Marker}",
        $"password%3A{Marker}",
        $"{{\\\"password\\\":\\\"{Marker}\\\"}}",
        $"{{\"password\":\"{Marker}\"}}",
        $"<Password>{Marker}</Password>",
        $"password:\r\n{Marker}",
        $"password\r\n{Marker}",
        $"password {Marker}",
        $"password：{Marker}",
        $"pass={Marker}",
        $"-Pass {Marker}",
        $"passphrase={Marker}",
        $"pin={Marker}",
        $"sig={Marker}",
        $"cookie: SESSION={Marker}",
        $"Set-Cookie: id={Marker}",
        $"Authorization: Negotiate {Marker}",
        $"Authorization: NTLM {Marker}",
        $"Authorization: Digest response=\"{Marker}\"",
        $"password: \"{Marker} def",
        $"password: a'{Marker}",
        $"the password: {Marker}",
        $"password: correct. {Marker}",
        $"Server=cm01;Password=my {Marker} phrase;Database=CM_MCM",
        $"Bearer {Marker}",
        $"client_secret={Marker}&grant=x",
        $"sas=sv=2020&sig={Marker}"
    };

    [Theory]
    [MemberData(nameof(Secrets))]
    public void ALogLineHasNoTextOfTheFailureWhateverTheForm(string secret)
    {
        var text = $"Zfailstart {secret} Yfailend";
        var exception = new InvalidOperationException(text, new ArgumentException(text));

        foreach (var line in new[]
        {
            SiteQueryFailure.Describe(text), SiteQueryFailure.Describe(null, exception), SiteQueryFailure.Describe(text, exception),
            SiteQueryFailure.Describe("ERROR:QUERY_FAILED " + text), SiteQueryFailure.Words(text), SiteQueryFailure.Safe(text)
        })
        {
            Assert.DoesNotContain(Marker, line);
            Assert.DoesNotContain("Zfailstart", line);
            Assert.DoesNotContain("Yfailend", line);
            Assert.DoesNotContain("password", line, StringComparison.OrdinalIgnoreCase);
            Assert.True(line.Length < 400, $"{line.Length} characters in a line.");
        }
    }

    [Theory]
    [InlineData(null, "none")]
    [InlineData("", "none")]
    [InlineData("ERROR:QUERY_FAILED", "ERROR:QUERY_FAILED")]
    [InlineData("ERROR:SITE_DRIVE_FAILED", "ERROR:SITE_DRIVE_FAILED")]
    [InlineData("ERROR:SITE_CODE_MISMATCH", "ERROR:SITE_CODE_MISMATCH")]
    [InlineData("ERROR:CM_CMDLETS_NOT_AVAILABLE", "ERROR:CM_CMDLETS_NOT_AVAILABLE")]
    [InlineData("query timed out after 90s", "timeout")]
    [InlineData("Access is denied.", "access denied")]
    [InlineData("The RPC server is unavailable.", "unreachable")]
    [InlineData("anything else with password=x", "unknown")]
    [InlineData("query exited 5", "query exited 5")]
    [InlineData("query exited 5 password=x", "query exited 5")]
    [InlineData("query exited 99999999", "query exited 99999999")]
    // Review 7, F3: an unknown code, a negative exit code and a long one keep a safe token; none keeps a part of the text.
    [InlineData("query exited -1", "query exited -1")]
    [InlineData("query exited 007", "query exited 7")]
    [InlineData("query exited 0", "query exited 0")]
    [InlineData("query exited 12345678901234567890 password=x", "query exited out of range")]
    [InlineData("query exited abc password=x", "query exited unreadable")]
    [InlineData("query exited ", "query exited unreadable")]
    [InlineData("ERROR:SOMETHING_NEW", "ERROR:SOMETHING_NEW")]
    [InlineData("ERROR:SOMETHING_NEW: Logon failed password=x", "ERROR:SOMETHING_NEW")]
    [InlineData("ERROR:E2 detail", "ERROR:E2")]
    [InlineData("ERROR:lower password=x", "unknown")]
    [InlineData("ERROR:X", "unknown")]
    [InlineData("ERROR:", "unknown")]
    [InlineData("ERROR:ABC=password", "ERROR:ABC")]
    [InlineData("ERROR:ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789ABCDEFGHIJKLMNOP", "unknown")]
    public void TheLogLineNamesTheStableCode(string? reason, string code)
    {
        Assert.Equal(code, SiteQueryFailure.Code(reason));
        Assert.StartsWith($"Code {code}.", SiteQueryFailure.Describe(reason));
    }

    [Fact]
    public void TheLogLineNamesTheTypeOfTheExceptionAndNotItsMessage()
    {
        var line = SiteQueryFailure.Describe(null, new InvalidOperationException("Logon failed for svc", new TimeoutException("inner secret")));

        Assert.Equal($"Code unknown. Type InvalidOperationException. {SiteQueryFailure.UnknownReason}", line);
        Assert.DoesNotContain("Logon", line);
        Assert.DoesNotContain("inner", line);
    }

    // Review 7, F3: the sentence for a reason that nobody knows says nothing about the log, because the log has no more than the code and the type.
    [Fact]
    public void TheSentenceForAnUnknownReasonMakesNoClaimAboutTheLog()
    {
        Assert.DoesNotContain("log", SiteQueryFailure.UnknownReason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("detail", SiteQueryFailure.Words("anything else"), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("The log has", SiteQueryFailure.Describe("anything else", new InvalidOperationException("x")));
    }

    // Review 7, F8: the host of the log line is as the settings hold it. Only control characters and line breaks leave it.
    [Theory]
    [InlineData("fe80::1%12")]
    [InlineData("2001:db8:85a3::8a2e:370:7334")]
    [InlineData("[2001:db8::1]:8530")]
    [InlineData("m\u00FCnchen-cm01.beispiel.example")]
    [InlineData("\u30B5\u30FC\u30D001.example.jp")]
    [InlineData("cm01.contoso.com,1433")]
    [InlineData("cm01\\INSTANCE")]
    public void ThePlaceOfTheLogLineKeepsAHostAsTheSettingsHoldIt(string host)
    {
        Assert.Equal($"site MCM on {host}", SiteQueryFailure.Place("MCM", host));
    }

    [Fact]
    public void ThePlaceOfTheLogLineKeepsALongNameAndRemovesLineBreaks()
    {
        var fqdn = string.Join('.', Enumerable.Repeat(new string('a', 40), 5)) + ".example";
        Assert.True(fqdn.Length is > 64 and <= 255);
        Assert.Equal($"site MCM on {fqdn}", SiteQueryFailure.Place("MCM", fqdn));
        Assert.Equal("site none on none", SiteQueryFailure.Place("", null));
        Assert.Equal("site MCM on cm01FORGED line", SiteQueryFailure.Place("MCM", "cm01\r\nFORGED line"));
        Assert.Equal("site MCM on ab", SiteQueryFailure.Place("MCM", "a\u2028b\u2029\t\0"));
        Assert.Equal("site none on none", SiteQueryFailure.Place("\r\n", "\0"));
        // At most 255 characters of a name.
        Assert.Equal(255, SiteQueryFailure.Place("M", new string('h', 400)).Length - "site M on ".Length);
    }

    [Fact]
    public void NoSentenceOfTheVocabularyIsAnImperative()
    {
        foreach (var reason in new[]
        {
            "ERROR:QUERY_FAILED", "ERROR:SITE_DRIVE_FAILED", "ERROR:SITE_CODE_MISMATCH", "ERROR:CM_CMDLETS_NOT_AVAILABLE", "timed out",
            "Access is denied.", "The RPC server is unavailable.", "x", SiteQueryFailure.TestTimeout, SiteQueryFailure.NoReason
        })
        {
            var words = SiteQueryFailure.Words(reason);
            foreach (var sentence in words.Split(". ", StringSplitOptions.RemoveEmptyEntries))
                Assert.DoesNotMatch(@"^(Check|Verify|Correct|Open|Select|Try|Make|Ensure|Contact|Install|Restart)\b", sentence);
        }
    }

    // A failure of the reconnector itself: the line has the number and the kind of the test, the place, the code and the type, and no message.

    private static SiteStateService NewState()
    {
        var state = new SiteStateService(() => new AppSettings
        {
            SiteCode = "MCM", ProviderMachine = "cm01.contoso.com", FileShareRoot = "\\\\cm01\\share", Systems = new SystemsInUse { ConfigMgr = true, Intune = false, Wsus = false }
        }, () => true);
        state.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
        return state;
    }

    [Fact]
    public void ATestThatEndsWithAnErrorWritesALineWithTheTypeAndNoMessage()
    {
        var lines = new List<string>();
        var state = NewState();
        var reconnector = new ConfigMgrReconnector(state, _ => throw new InvalidOperationException($"Logon failed https://svc:Pa#ss1{Marker}@cm01/x"), log: lines.Add);

        reconnector.TestNowAsync().GetAwaiter().GetResult();

        var line = Assert.Single(lines);
        Assert.Contains("operator test 1", line);
        Assert.Contains("site MCM on cm01.contoso.com", line);
        Assert.Contains("Type InvalidOperationException", line);
        Assert.Contains("Code ", line);
        Assert.DoesNotContain(Marker, line);
        Assert.DoesNotContain("Logon", line);
        Assert.DoesNotContain(Marker, state.ConfigMgrFailure);
        Assert.Equal(SiteQueryFailure.UnknownReason, state.ConfigMgrFailure);
    }

    [Fact]
    public void ATestThatRunsPastTheTimeLimitWritesALineWithTheTimeoutCode()
    {
        var lines = new List<string>();
        var state = NewState();
        var hung = new TaskCompletionSource();
        var reconnector = new ConfigMgrReconnector(state, _ => hung.Task, null, TimeSpan.FromSeconds(1), (_, _) => Task.CompletedTask, lines.Add);

        reconnector.TestNowAsync().GetAwaiter().GetResult();

        var line = Assert.Single(lines);
        Assert.Contains("Code timeout.", line);
        Assert.Contains(SiteQueryFailure.TestTimeout, line);
        Assert.Equal(SiteQueryFailure.TestTimeout, state.ConfigMgrFailure);
        hung.SetResult();
    }

    // Review 6, M5: a network nudge that arrives while a test of the timer runs is not lost when that test ends.

    [Fact]
    public void ANetworkNudgeDuringATestOfTheTimerPlansTheNextTestWithinOneMinimumGapOfItsEnd()
    {
        var h = AfterFiveFailures();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;
        h.Now = h.Reconnector.NextAttempt!.Value;
        var running = h.Reconnector.Tick()!;
        Assert.True(h.Reconnector.IsTesting);
        h.Advance(TimeSpan.FromSeconds(5));

        Assert.Null(h.Reconnector.NudgeAfterNetworkChange());
        h.Advance(TimeSpan.FromSeconds(5));
        gate.SetResult();
        running.GetAwaiter().GetResult();

        // Without the plan the backoff of the timer (10 minutes) would hold the next test.
        Assert.True(h.Reconnector.NextAttempt!.Value - h.Now <= ConfigMgrReconnector.MinimumGap, h.Reconnector.NextAttempt.ToString());
        var runs = h.Runs;
        h.Advance(ConfigMgrReconnector.MinimumGap);
        Assert.NotNull(h.Reconnector.Tick());
        Assert.Equal(runs + 1, h.Runs);
    }

    // Review 6, M6: two presses of one strip that wait for the same test say its result once.

    [Fact]
    public void TwoPressesOfOneStripThatWaitForOneTestAnnounceItOnce()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;
        var vm = new ContextStripViewModel(h.State, h.Reconnector);
        var heard = new List<(object? Origin, string Message)>();
        vm.AnnouncedFor += (origin, message) => heard.Add((origin, message));
        var strip = new object();
        var command = (CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.Systems[0].TestCommand!;

        var first = command.ExecuteAsync(strip);
        var second = command.ExecuteAsync(strip);
        gate.SetResult();
        Task.WaitAll(first, second);

        Assert.Single(heard);
        Assert.Same(strip, heard[0].Origin);
        Assert.Equal(1, h.Runs);

        // The next test is a new test and is said again.
        command.ExecuteAsync(strip).GetAwaiter().GetResult();
        Assert.Equal(2, heard.Count);
    }

    // Review 7, F7: the flag of a network nudge belongs to the test that it found. A newer test that starts in the gap between the end of the old
    // test and its clean-up keeps its own flag, so the end of the newer test plans the next one soon.

    [Fact]
    public void ANetworkNudgeDuringANewerTestIsNotLostWhenTheOlderTestFinishesItsCleanUp()
    {
        var h = AfterFiveFailures();
        var gate = new TaskCompletionSource();
        var gate2 = new TaskCompletionSource();
        h.Body = () => gate.Task;
        h.Now = h.Reconnector.NextAttempt!.Value;
        Task? second = null;
        h.Reconnector.EndedHook = number =>
        {
            if (second is not null) return;
            // The newer test of the timer starts after the old one ended and before its clean-up.
            h.Advance(TimeSpan.FromSeconds(31));
            h.Body = () => gate2.Task;
            second = h.Reconnector.Tick();
            Assert.NotNull(second);
            Assert.Null(h.Reconnector.NudgeAfterNetworkChange());
        };
        var first = h.Reconnector.Tick()!;
        h.Advance(TimeSpan.FromSeconds(5));
        gate.SetResult();
        first.GetAwaiter().GetResult();
        Assert.True(h.Reconnector.IsTesting);

        h.Advance(TimeSpan.FromSeconds(5));
        gate2.SetResult();
        second!.GetAwaiter().GetResult();

        // Without its own flag the end of the newer test would leave the backoff of the timer (10 minutes) as the wait.
        Assert.True(h.Reconnector.NextAttempt!.Value - h.Now <= ConfigMgrReconnector.MinimumGap, h.Reconnector.NextAttempt.ToString());
    }

    // Review 7, F9: a failure that repeats writes one line for the tests that nobody asked for, and a test of the operator always writes its line.

    [Fact]
    public void AFailureThatRepeatsInTheBackgroundWritesOneLineAndAnOperatorTestAlwaysWritesItsLine()
    {
        var lines = new List<string>();
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var kind = 0;
        var reconnector = new ConfigMgrReconnector(NewState(), _ => throw (kind == 0 ? new InvalidOperationException("Zq7First") : new TimeoutException("Zq7Second")), () => now, log: lines.Add);

        for (var i = 0; i < 5; i++)
        {
            reconnector.Nudge()!.GetAwaiter().GetResult();
            now += TimeSpan.FromMinutes(2);
        }
        Assert.Single(lines);
        Assert.DoesNotContain("Zq7First", lines[0]);

        // The operator asked: the line is written.
        reconnector.TestNowAsync().GetAwaiter().GetResult();
        Assert.Equal(2, lines.Count);
        now += TimeSpan.FromMinutes(11);

        // Another failure (another type of exception) is a change: it writes.
        kind = 1;
        reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(3, lines.Count);
        Assert.Contains("Type TimeoutException", lines[2]);

        // The same failure after the interval writes once more.
        now += FailureLogThrottle.Interval + TimeSpan.FromMinutes(1);
        reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(4, lines.Count);
        now += TimeSpan.FromMinutes(11);
        reconnector.Nudge()!.GetAwaiter().GetResult();
        Assert.Equal(4, lines.Count);
    }

    // Review 7, F6: the strip of the latest press says the result: a press of the strip of a dialog, after the main strip, is the one that counts.

    [Fact]
    public void TheResultIsSaidToTheStripOfTheLatestPressOfTheTest()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;
        var vm = new ContextStripViewModel(h.State, h.Reconnector);
        var heard = new List<(object? Origin, string Message)>();
        vm.AnnouncedFor += (origin, message) => heard.Add((origin, message));
        var main = new object();
        var dialog = new object();
        var command = (CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)vm.Systems[0].TestCommand!;

        var first = command.ExecuteAsync(main);
        var second = command.ExecuteAsync(dialog);
        gate.SetResult();
        Task.WaitAll(first, second);

        var said = Assert.Single(heard);
        Assert.Same(dialog, said.Origin);

        // A press after the test ended is a new test, said to the strip that pressed.
        command.ExecuteAsync(main).GetAwaiter().GetResult();
        Assert.Equal(2, heard.Count);
        Assert.Same(main, heard[1].Origin);
    }

    // Review 7, F4: a press while a test of the operator runs waits for that test. The test is not called a second time; a test that nobody asked for is taken over.

    [Fact]
    public void ASecondPressWhileATestOfTheOperatorRunsMakesNoSecondCallOfTheTest()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;

        var first = h.Reconnector.RunTestNowAsync();
        var second = h.Reconnector.RunTestNowAsync();
        gate.SetResult();
        Task.WaitAll(first, second);

        Assert.Equal([false], h.Asked);
        Assert.Equal(1, h.Runs);
        Assert.Equal(first.Result, second.Result);
    }

    [Fact]
    public void APressWhileATestThatNobodyAskedForRunsTakesItOver()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        h.Body = () => gate.Task;
        h.Now = h.Reconnector.NextAttempt!.Value;
        var background = h.Reconnector.Tick()!;

        var press = h.Reconnector.RunTestNowAsync();
        gate.SetResult();
        Task.WaitAll(background, press);

        Assert.Equal([true, false], h.Asked);
        Assert.Equal(1, h.Runs);
    }
}
