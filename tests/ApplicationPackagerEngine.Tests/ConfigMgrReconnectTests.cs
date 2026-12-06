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

        public Harness(ConfigMgrConnectionState first = ConfigMgrConnectionState.Failed)
        {
            State = new SiteStateService(() => Settings, () => true, handler => Saved = handler);
            Reconnector = new ConfigMgrReconnector(State, RunAsync, () => Now);
            if (first != ConfigMgrConnectionState.Unknown) State.SetConfigMgrConnection(first, first == ConfigMgrConnectionState.Failed ? "The site did not answer." : "");
        }

        private async Task RunAsync(bool background)
        {
            Runs++;
            Background.Add(background);
            MaxRunning = Math.Max(MaxRunning, ++Running);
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
            Assert.StartsWith(item.Text, item.AutomationName);
            Assert.Contains("test", item.AutomationName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
