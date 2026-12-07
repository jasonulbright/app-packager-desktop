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
        h.Advance(TimeSpan.FromSeconds(11));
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

    // Finding 6: the masking.

    [Theory]
    [InlineData("{\"user\":\"svc\",\"password\":\"Hunter2\"}", "Hunter2")]
    [InlineData("sqlcmd failed with -Password Hunter2 -Server cm01", "Hunter2")]
    [InlineData("--password Hunter2 was refused", "Hunter2")]
    [InlineData("The header was Authorization: Bearer abc.def-123/xyz= and then", "abc.def-123/xyz=")]
    [InlineData("Basic dXNlcjpIdW50ZXIy was sent", "dXNlcjpIdW50ZXIy")]
    [InlineData("login pw=Hunter2 failed", "Hunter2")]
    [InlineData("Server=cm01;Password=my secret phrase;Database=CM_MCM", "phrase")]
    [InlineData("password=\"a;b c\" was wrong", "b c")]
    [InlineData("Password={Hun;ter2};Database=x", "ter2")]
    [InlineData("Connect to https://svc:Hun/ter2@cm01/AdminService failed", "ter2")]
    [InlineData("pwd: Hunter; retry", "Hunter")]
    // Review 2, N4: names that end a longer word, Basic and Bearer of any letters, the colon form with words after it.
    [InlineData("access_token=Hunter2", "Hunter2")]
    [InlineData("refresh_token: Hunter2abc", "Hunter2abc")]
    [InlineData("AccessToken=Hunter2", "Hunter2")]
    [InlineData("DbPassword=Hunter2;x=1", "Hunter2")]
    [InlineData("Authorization: Basic dXNlcjpwYXNz", "dXNlcjpwYXNz")]
    [InlineData("Authorization: Bearer abcd1234", "abcd1234")]
    [InlineData("password: letmein and more text", "letmein")]
    [InlineData("API key: abc 123", "abc")]
    [InlineData("API key: abc 123", "123")]
    [InlineData("client_secret=Hunter2&grant=x", "Hunter2")]
    // Review 3, D8: the colon form hides the whole clause, and a port that an at-sign follows is an account.
    [InlineData("password: correct horse battery staple", "horse")]
    [InlineData("password: correct horse battery staple", "staple")]
    [InlineData("logon failed, password: correct horse battery staple; retry", "battery")]
    [InlineData("https://svc:1234/abc@cm01/x", "1234")]
    [InlineData("https://svc:1234/abc@cm01/x", "abc")]
    // Review 4, F1: a Bearer word of letters only is a credential after Authorization and also alone; F11: plausible passwords after the colon.
    [InlineData("Authorization: Bearer abcdefghijklmnopqrst", "abcdefghijklmnopqrst")]
    [InlineData("Authorization: Bearer abcdefgh", "abcdefgh")]
    [InlineData("Authorization: Basic abcdefgh", "abcdefgh")]
    [InlineData("Bearer abcdefgh", "abcdefgh")]
    [InlineData("Bearer Abcdefghijklmnop", "Abcdefghijklmnop")]
    [InlineData("Bearer abcdefghijklmnopqrst", "abcdefghijklmnopqrst")]
    [InlineData("password: login", "login")]
    [InlineData("password: valid", "valid")]
    [InlineData("password: account", "account")]
    [InlineData("password: ok", "ok")]
    [InlineData("password: none", "none")]
    [InlineData("password: check", "check")]
    [InlineData("password: see", "see")]
    [InlineData("password: set", "set")]
    [InlineData("The token: Hunter2", "Hunter2")]
    [InlineData("Current password: correct horse", "horse")]
    [InlineData("password: abc. Retry later; next", "abc")]
    [InlineData("Authorization: Bearer eyJhbGci.eyJzdWIi.sig12", "eyJhbGci")]
    [InlineData("Authorization: Basic QWxhZGRpbjpvcGVu", "QWxhZGRpbjpvcGVu")]
    public void TheMaskHidesEveryFormOfACredential(string text, string secret)
    {
        Assert.DoesNotContain(secret, SiteQueryFailure.Mask(text));
        Assert.DoesNotContain(secret, SiteQueryFailure.Safe(text));
    }

    [Theory]
    [InlineData("Password: The user name or password is incorrect")]
    [InlineData("The password is incorrect for CONTOSO\\svc")]
    [InlineData("The token expired at noon")]
    // Review 2, N5: the colon form in a sentence, a port and a path with an at-sign, and a word that is not a header value.
    [InlineData("The token: expired.")]
    [InlineData("The secret: missing")]
    [InlineData("http://cm01:80/foo")]
    [InlineData("http://cm01:80/ and more")]
    // Review 3, D8: plain words after Basic and Bearer, and a sentence after the colon.
    [InlineData("Basic Authentication failed")]
    [InlineData("Bearer authentication required")]
    [InlineData("Invalid token: signature mismatch")]
    [InlineData("Invalid password: policy requires 8 characters")]
    [InlineData("The password: was reset")]
    // Review 4, F2: the full stop at the end of a word and a hyphen between letters are no symbols.
    [InlineData("Only Basic authentication.")]
    [InlineData("Use Bearer token-based access")]
    [InlineData("Bearer token expired")]
    [InlineData("Basic settings are missing")]
    [InlineData("passwords=none")]
    [InlineData("Server=cm01;Database=CM_MCM;Integrated Security=SSPI")]
    public void TheMaskLeavesAnOrdinarySentenceAlone(string text) => Assert.Equal(text, SiteQueryFailure.Mask(text));

    // Review 4, F3: the host of a URL stays.

    [Theory]
    [InlineData("http://cm01:80/foo@bar", "http://cm01:***@bar")]
    [InlineData("https://svc:1234/abc@cm01/x", "https://svc:***@cm01/x")]
    [InlineData("https://svc:Hun/ter2@cm01/AdminService failed", "https://svc:***@cm01/AdminService failed")]
    [InlineData("https://cm01:443/AdminService/wmi/x@y", "https://cm01:***@y")]
    [InlineData("Connect to https://cm01:443/AdminService failed", "Connect to https://cm01:443/AdminService failed")]
    public void TheMaskKeepsTheUserOrTheHostOfAUrl(string text, string expected) => Assert.Equal(expected, SiteQueryFailure.Mask(text));

    // Review 4, F11: the value runs to the end of its sentence.

    [Fact]
    public void TheMaskHidesTheValueToTheEndOfItsSentenceAndKeepsTheNextSentence()
    {
        Assert.Equal("password: ***. Retry later; next", SiteQueryFailure.Mask("password: abc. Retry later; next"));
        Assert.Equal("password: ***. Try again", SiteQueryFailure.Mask("password: correct horse battery staple. Try again"));
        Assert.Equal("pwd: ***; retry", SiteQueryFailure.Mask("pwd: Hunter; retry"));
        Assert.Equal("password: ***", SiteQueryFailure.Mask("password: a.b.c"));
    }

    // Review 4, F4: a text with many "://" cost a quadratic time; the text is cut at 8 KB, every pattern has a time limit.

    [Fact]
    public void ARepeatedUrlMarkDoesNotTakeAQuadraticTime()
    {
        var text = string.Concat(Enumerable.Repeat("://1", 60000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var masked = SiteQueryFailure.Mask(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), watch.Elapsed.ToString());
        Assert.True(masked.Length <= 8192 + 3);
        Assert.EndsWith("...", masked);
    }

    [Fact]
    public void EveryPatternOfTheMaskHasATimeLimit()
    {
        var fields = typeof(SiteQueryFailure).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(System.Text.RegularExpressions.Regex)).ToList();
        Assert.NotEmpty(fields);
        Assert.All(fields, f => Assert.NotEqual(System.Text.RegularExpressions.Regex.InfiniteMatchTimeout,
            ((System.Text.RegularExpressions.Regex)f.GetValue(null)!).MatchTimeout));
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

    [Fact]
    public void TheMaskStaysFastOnAHostileText()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var text in new[] { "password" + new string(' ', 200000), "Bearer " + new string('a', 200000), "://" + string.Concat(Enumerable.Repeat("a:", 100000)),
                     "password: " + string.Concat(Enumerable.Repeat("x1 ", 50000)), "token: " + string.Concat(Enumerable.Repeat("1a ", 70000)), "://a:" + new string('b', 200000) })
            SiteQueryFailure.Mask(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }

    [Fact]
    public void TheMaskKeepsTheDatabaseAndTheServerOfAConnectionString()
    {
        var masked = SiteQueryFailure.Mask("Server=cm01;Password=my secret phrase;Database=CM_MCM");
        Assert.Contains("Server=cm01", masked);
        Assert.Contains("Database=CM_MCM", masked);
    }

    [Fact]
    public void TheSafeTextNeverCutsASurrogatePairAndTheLogKeepsTheFullDetail()
    {
        var text = new string('x', 196) + "\U0001F600\U0001F600";
        var safe = SiteQueryFailure.Safe(text);
        Assert.True(safe.Length <= 200);
        for (var i = 0; i < safe.Length; i++)
        {
            if (char.IsHighSurrogate(safe[i])) Assert.True(i + 1 < safe.Length && char.IsLowSurrogate(safe[i + 1]), "A high surrogate has no partner.");
            if (char.IsLowSurrogate(safe[i])) Assert.True(i > 0 && char.IsHighSurrogate(safe[i - 1]), "A low surrogate has no partner.");
        }

        var long2 = "first line\n" + new string('y', 400) + " password=Hunter2";
        var masked = SiteQueryFailure.Mask(long2);
        Assert.True(masked.Length > 400);
        Assert.DoesNotContain("Hunter2", masked);
        Assert.Contains("first line", masked);
    }
}
