using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Tests.AddFlow;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-223 review 1: the connection test of the Packages page as the strip uses it. A background test writes no failure line and no notice, a
/// test is not dropped when the host changes during it, a lost connection (QUERY_FAILED) is retested, and a permanent failure is marked.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class PackagesConnectionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apd-pkgconn-" + Guid.NewGuid().ToString("N"));
    private readonly string? _saved = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);

    public PackagesConnectionTests()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
        Directory.CreateDirectory(AppDataPaths.Root);
        File.WriteAllText(SettingsService.SettingsPath,
            """{ "FirstRunCompleted": true, "SiteCodeSaved": true, "Systems": { "ConfigMgr": true, "Intune": false, "Wsus": false }, "SiteCode": "P01", "ProviderMachine": "cm01.contoso.com", "FileShareRoot": "\\\\cm01\\share" }""");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _saved);
        TestCleanup.DeleteDirectory(_root);
    }

    private sealed class Site(SettingsService settings) : MecmQueryService(settings)
    {
        public Func<Task<MecmQueryResult>> Answer { get; set; } = () => Task.FromResult(MecmQueryResult.NotFound());
        public List<string> Providers { get; } = [];
        private readonly SettingsService _settings = settings;

        public override Task<MecmQueryResult> QueryVersionAsync(string cmName, CancellationToken ct = default, string? arpName = null)
        {
            Providers.Add(_settings.Load().ProviderMachine);
            return Answer();
        }
    }

    private sealed record Parts(PackagesViewModel ViewModel, Site Site, SiteStateService State, SettingsService Settings, FakeSnackbar Snackbar, List<ConfigMgrConnectionState> Seen);

    private static Parts Create()
    {
        var settings = new SettingsService();
        var viewModel = PublishRunKit.Create(settings, new PublishRunKit.Dialogs());
        var site = new Site(settings);
        var state = new SiteStateService(settings.Load, () => true, _ => { }, _ => { });
        var snackbar = new FakeSnackbar();
        PublishRunKit.Set(viewModel, "_mecmQueryService", site);
        PublishRunKit.Set(viewModel, "_siteState", state);
        PublishRunKit.Set(viewModel, "_snackbarService", snackbar);
        var seen = new List<ConfigMgrConnectionState>();
        state.Changed += () => seen.Add(state.ConfigMgr);
        return new Parts(viewModel, site, state, settings, snackbar, seen);
    }

    private static void Note(PackagesViewModel viewModel, MecmQueryResult result) =>
        typeof(PackagesViewModel).GetMethod("NoteSiteQuery", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewModel, [result]);

    [Fact]
    public async Task ABackgroundTestThatFailsWritesNoNoticeAndNoTestingState()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));

        await p.ViewModel.TestConnectionFromStripAsync(background: true);

        Assert.Equal(ConfigMgrConnectionState.Failed, p.State.ConfigMgr);
        Assert.Contains("site drive", p.State.ConfigMgrFailure);
        // The line of a background failure holds the code: the page says "the log has the detail" and it is true (review 6, M7).
        Assert.Contains("Connection failed (background test 1", p.ViewModel.LogText);
        Assert.DoesNotContain("Testing connection", p.ViewModel.LogText);
        Assert.Empty(p.Snackbar.Shown);
        // The reason is not wiped by a Testing state while the background test runs.
        Assert.DoesNotContain(ConfigMgrConnectionState.Testing, p.Seen);
    }

    [Fact]
    public async Task ATestThatTheOperatorStartsStillShowsTestingAWriteAFailureLineAndANotice()
    {
        // The notice builds an icon, which needs a thread with an apartment.
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();
            p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));

            await p.ViewModel.TestConnectionFromStripAsync(background: false);

            Assert.Contains(ConfigMgrConnectionState.Testing, p.Seen);
            Assert.Contains("ConfigMgr: Connection failed", p.ViewModel.LogText);
            Assert.Single(p.Snackbar.Shown);
        }
    }

    [Fact]
    public async Task AHostChangeDuringATestDoesNotDropTheTestOfTheNewHost()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        var gate = new TaskCompletionSource<MecmQueryResult>();
        var first = true;
        p.Site.Answer = () =>
        {
            if (!first) return Task.FromResult(MecmQueryResult.NotFound());
            first = false;
            return gate.Task;
        };

        var slow = p.ViewModel.TestConnectionFromStripAsync(background: false);
        var settings = p.Settings.Load();
        settings.ProviderMachine = "cm02.contoso.com";
        p.Settings.Save(settings);
        // The app refreshes the shared state when the operator saved the settings.
        p.State.Refresh();
        await p.ViewModel.TestConnectionFromStripAsync(background: false);

        // The test of the new host ran although the first one had not returned, and its answer shows.
        Assert.Equal(["cm01.contoso.com", "cm02.contoso.com"], p.Site.Providers);
        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);

        // The late answer of the old host proves nothing about the new one.
        gate.SetResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));
        await slow;
        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
    }

    [Fact]
    public async Task ASecondTestOfTheSameSiteWhileOneRunsStartsNoSecondQuery()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        var gate = new TaskCompletionSource<MecmQueryResult>();
        p.Site.Answer = () => gate.Task;

        var first = p.ViewModel.TestConnectionFromStripAsync(background: false);
        await p.ViewModel.TestConnectionFromStripAsync(background: true);
        gate.SetResult(MecmQueryResult.NotFound());
        await first;

        Assert.Single(p.Site.Providers);
    }

    // Review 2, N2: a test of the operator while a test that nobody asked for runs is not dropped.

    [Fact]
    public void ATestOfTheOperatorTakesOverABackgroundTestOfTheSameSiteAndShowsTheResult()
    {
        // The notice builds an icon, which needs a thread with an apartment.
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();
            var gate = new TaskCompletionSource<MecmQueryResult>();
            p.Site.Answer = () => gate.Task;

            var background = p.ViewModel.TestConnectionFromStripAsync(background: true);
            Assert.DoesNotContain(ConfigMgrConnectionState.Testing, p.Seen);
            var operatorTest = p.ViewModel.TestConnectionFromStripAsync(background: false);

            // The operator sees feedback at once, and no second query starts.
            Assert.Equal(ConfigMgrConnectionState.Testing, p.State.ConfigMgr);
            Assert.Single(p.Site.Providers);

            gate.SetResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));
            await background;
            await operatorTest;

            Assert.Equal(ConfigMgrConnectionState.Failed, p.State.ConfigMgr);
            Assert.Contains("ConfigMgr: Connection failed", p.ViewModel.LogText);
            Assert.Single(p.Snackbar.Shown);
            Assert.Single(p.Site.Providers);
        }
    }

    // Review 2, N7: a test that nobody asked for writes no line of the log, also when it succeeds.

    [Fact]
    public async Task ABackgroundTestThatSucceedsWritesNoLogLine()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();

        await p.ViewModel.TestConnectionFromStripAsync(background: true);

        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
        Assert.DoesNotContain("ConfigMgr:", p.ViewModel.LogText);
    }

    [Fact]
    public async Task ABackgroundTestOfASiteThatIsNotConfiguredWritesNoLogLine()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        var settings = p.Settings.Load();
        settings.SiteCode = "";
        p.Settings.Save(settings);

        await p.ViewModel.TestConnectionFromStripAsync(background: true);

        Assert.DoesNotContain("ConfigMgr:", p.ViewModel.LogText);
    }

    // Review 2, N11: a test that never returns does not hold the page for good.

    [Fact]
    public async Task ATestThatNeverReturnsEndsFailedAfterTheLimitAndTheNextTestRuns()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        p.ViewModel.ConnectionTestLimit = TimeSpan.FromMilliseconds(300);
        var hang = true;
        p.Site.Answer = () => hang ? new TaskCompletionSource<MecmQueryResult>().Task : Task.FromResult(MecmQueryResult.NotFound());

        var first = p.ViewModel.TestConnectionFromStripAsync(background: true);
        Assert.Same(first, await Task.WhenAny(first, Task.Delay(TimeSpan.FromSeconds(20))));

        Assert.Equal(ConfigMgrConnectionState.Failed, p.State.ConfigMgr);
        Assert.Contains("did not finish in time", p.State.ConfigMgrFailure);
        hang = false;
        var second = p.ViewModel.TestConnectionFromStripAsync(background: true);
        Assert.Same(second, await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(20))));
        Assert.Equal(2, p.Site.Providers.Count);
        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
    }

    [Fact]
    public async Task ALostProviderConnectionDuringARunShowsNotVerifiedAndTheReconnectorRestoresIt()
    {
        // The scenario of the owner: connected, a run query fails with QUERY_FAILED (a dropped provider connection), the status turns orange.
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        await p.ViewModel.TestConnectionFromStripAsync(background: false);
        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        using var reconnector = new ConfigMgrReconnector(p.State, p.ViewModel.TestConnectionFromStripAsync, () => now);

        Note(p.ViewModel, MecmQueryResult.Failure("ERROR:QUERY_FAILED"));

        Assert.Equal(SystemState.Ready, p.State.Current.For("ConfigMgr").State);
        var item = new ContextStripViewModel(p.State, reconnector).Systems[0];
        Assert.Equal("ConfigMgr not verified", item.Text);
        Assert.Equal("Unverified", item.StateKey);
        Assert.True(item.CanTest);
        Assert.Contains("did not complete", item.ToolTip);

        // By itself.
        now += TimeSpan.FromSeconds(31);
        await reconnector.Tick()!;
        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);

        // And by the button.
        Note(p.ViewModel, MecmQueryResult.Failure("ERROR:QUERY_FAILED"));
        Assert.Equal(ConfigMgrConnectionState.Unknown, p.State.ConfigMgr);
        item.TestCommand!.Execute(null);
        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
    }

    [Theory]
    [InlineData("ERROR:CM_CMDLETS_NOT_AVAILABLE", true)]
    [InlineData("ERROR:SITE_CODE_MISMATCH", true)]
    [InlineData("ERROR:SITE_DRIVE_FAILED", false)]
    public async Task AFailureThatNoWaitCuresIsMarkedPermanent(string reason, bool permanent)
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure(reason));

        await p.ViewModel.TestConnectionFromStripAsync(background: true);

        Assert.Equal(ConfigMgrConnectionState.Failed, p.State.ConfigMgr);
        Assert.Equal(permanent, p.State.ConfigMgrFailurePermanent);
    }

    [Fact]
    public async Task TheLogLineHoldsTheCodeThePlaceAndTheSentenceAndNoTextOfTheFailure()
    {
        // The notice builds an icon, which needs a thread with an apartment.
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();
            var detail = new string('d', 300);
            p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure("ERROR:QUERY_FAILED " + detail + " password=Hunter2"));

            await p.ViewModel.TestConnectionFromStripAsync(background: false);

            var line = p.ViewModel.LogText.Split('\n').Single(l => l.Contains("Connection failed"));
            Assert.Contains("(operator test 1, site P01 on cm01.contoso.com). Code ERROR:QUERY_FAILED. The site refused or did not complete the query.", line);
            Assert.DoesNotContain(detail, p.ViewModel.LogText);
            Assert.DoesNotContain("Hunter2", p.ViewModel.LogText);
            Assert.DoesNotContain("Hunter2", p.Snackbar.Shown.Single().Message);
            Assert.DoesNotContain("Hunter2", p.State.ConfigMgrFailure);
        }
    }

    [Fact]
    public async Task AFailureThatThrowsLogsTheTypeAndNotTheMessage()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        p.Site.Answer = () => throw new InvalidOperationException("Logon failed for https://svc:Pa#ss1@cm01/x", new ArgumentException("inner Hunter2"));

        await p.ViewModel.TestConnectionFromStripAsync(background: true);

        var line = p.ViewModel.LogText.Split('\n').Single(l => l.Contains("Connection failed"));
        Assert.Contains("(background test 1, site P01 on cm01.contoso.com). Code unknown. Type InvalidOperationException.", line);
        Assert.DoesNotContain("Logon", p.ViewModel.LogText);
        Assert.DoesNotContain("Hunter2", p.ViewModel.LogText);
        Assert.DoesNotContain("Pa#ss1", p.ViewModel.LogText);
    }

    // Review 6 (M7, M13): every place that logs, shows or stores a failure is free of the text of the failure. The text has every form of a secret.

    [Theory]
    [MemberData(nameof(ConfigMgrReconnectTests.Secrets), MemberType = typeof(ConfigMgrReconnectTests))]
    public void NoPlaceThatLogsOrShowsAFailureHasTheTextOfTheFailure(string secret)
    {
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();
            var text = $"Zfailstart {secret} Yfailend";
            var said = new List<string>();
            var reconnectorLines = new List<string>();
            using var reconnector = new ConfigMgrReconnector(p.State, p.ViewModel.TestConnectionFromStripAsync, log: reconnectorLines.Add);
            var strip = new ContextStripViewModel(p.State, reconnector);
            strip.Announced += said.Add;

            // The press (operator test), the timer path (background test), a result of a run query, and a test that throws.
            p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED " + text));
            ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)strip.Systems[0].TestCommand!).ExecuteAsync(null).GetAwaiter().GetResult();
            await p.ViewModel.TestConnectionFromStripAsync(background: true);
            p.Site.Answer = () => Task.FromResult(MecmQueryResult.NotFound());
            await p.ViewModel.TestConnectionFromStripAsync(background: false);
            Note(p.ViewModel, MecmQueryResult.Failure("ERROR:QUERY_FAILED " + text));
            Note(p.ViewModel, MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED " + text));
            p.Site.Answer = () => throw new InvalidOperationException(text, new ArgumentException(text));
            await p.ViewModel.TestConnectionFromStripAsync(background: true);
            await p.ViewModel.TestConnectionFromStripAsync(background: false);
            p.ViewModel.AppendLog(PackagesViewModel.QueryFailureLine("Contoso App", text));
            p.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, text);

            var places = new List<string>
            {
                p.ViewModel.LogText, string.Join("\n", p.Snackbar.Shown.Select(s => s.Title + " " + s.Message)), p.State.ConfigMgrFailure,
                string.Join("\n", strip.Systems.Select(s => s.Text + " " + s.ToolTip)), string.Join("\n", said), string.Join("\n", reconnectorLines),
                ApplicationPackagerUI.ViewModels.Pages.SettingsViewModel.SignalToolTip(p.State.Current),
                string.Join("\n", p.State.Current.Systems.Select(s => s.Text + " " + s.Reason))
            };
            Assert.NotEmpty(p.Snackbar.Shown);
            Assert.Contains("Connection failed", p.ViewModel.LogText);
            Assert.All(places, place =>
            {
                Assert.DoesNotContain(Marker, place);
                Assert.DoesNotContain("Zfailstart", place);
                Assert.DoesNotContain("Yfailend", place);
            });
        }
    }

    private const string Marker = "Zq7Marker";

    [Fact]
    public void NoLogCallOfTheConnectionCodeWritesTheTextOfAFailure()
    {
        // The guard of the sweep: a log call that is written later cannot put the text of a failure in a line without this test seeing it.
        foreach (var (file, risky) in new[]
        {
            (Path.Combine("src", "ApplicationPackagerUI", "ViewModels", "Pages", "PackagesViewModel.cs"), new[] { "FailureReason", "SiteQueryFailure.Mask" }),
            (Path.Combine("src", "ApplicationPackagerUI", "Services", "ConfigMgrReconnector.cs"), new[] { ".Message", "FailureReason" }),
            (Path.Combine("src", "ApplicationPackagerUI", "Services", "SiteStateService.cs"), new[] { ".Message", "FailureReason" }),
            (Path.Combine("src", "ApplicationPackagerUI", "App.xaml.cs"), new[] { ".Message", "FailureReason" })
        })
        {
            var lines = File.ReadAllLines(Path.Combine(ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot(), file));
            foreach (var line in lines.Where(l => l.Contains("AddLogLine(") || l.Contains("_log(") || l.Contains("AppendLog(")))
            {
                // The only way to put a failure in a line is Describe: it keeps the code, the type and the sentence.
                var checkedLine = line.Replace("SiteQueryFailure.Describe(result.FailureReason)", "").Replace("QueryFailureLine(p.Application, result.FailureReason)", "");
                foreach (var word in risky)
                    Assert.False(checkedLine.Contains(word, StringComparison.Ordinal), $"{file}: {line.Trim()}");
            }
        }
        Assert.DoesNotContain("string Mask(", File.ReadAllText(Path.Combine(ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerEngine", "Models", "SiteQueryFailure.cs")));
    }

    // Review 6 (M7): a background failure leaves a line, so the sentence "The log has the detail" is true.

    [Fact]
    public async Task ABackgroundTestThatFailsWritesALineWithTheCodeAndNoNotice()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));

        await p.ViewModel.TestConnectionFromStripAsync(background: true);

        Assert.Contains("ConfigMgr: Connection failed (background test 1, site P01 on cm01.contoso.com). Code ERROR:SITE_DRIVE_FAILED.", p.ViewModel.LogText);
        Assert.Empty(p.Snackbar.Shown);
    }

    [Fact]
    public async Task ARunQueryThatLosesTheConnectionWritesALineOnceWithTheCode()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        await p.ViewModel.TestConnectionFromStripAsync(background: false);

        Note(p.ViewModel, MecmQueryResult.Failure("ERROR:QUERY_FAILED some text"));
        Note(p.ViewModel, MecmQueryResult.Failure("ERROR:QUERY_FAILED some text"));

        var lines = p.ViewModel.LogText.Split('\n').Where(l => l.Contains("A query of a run changed the connection state")).ToList();
        var line = Assert.Single(lines);
        Assert.Contains("Code ERROR:QUERY_FAILED.", line);
        Assert.DoesNotContain("some text", line);
    }

    [Fact]
    public void TheLineOfAFailedRunQueryHasTheCodeAndNoText()
    {
        var line = PackagesViewModel.QueryFailureLine("Contoso App", "ERROR:QUERY_FAILED password=Hunter2");

        Assert.Equal("ERROR: The ConfigMgr query for Contoso App failed. Code ERROR:QUERY_FAILED. The site refused or did not complete the query.", line);
    }

    // Review 3, D3: an operator whose request meets a test that has ended already starts a test of its own; it does not leave "Testing..." behind.

    [Fact]
    public void ARequestOfTheOperatorThatMeetsAnEndedTestDoesNotLeaveTheTestingStateBehind()
    {
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();
            var key = typeof(PackagesViewModel).GetMethod("SiteKeyOf", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [p.Settings.Load()]);
            PublishRunKit.Set(p.ViewModel, "_connectionTestRunning", true);
            PublishRunKit.Set(p.ViewModel, "_connectionTestSite", key);
            PublishRunKit.Set(p.ViewModel, "_connectionTestBackground", true);
            PublishRunKit.Set(p.ViewModel, "_connectionTestTask", Task.CompletedTask);

            await p.ViewModel.TestConnectionFromStripAsync(background: false);

            Assert.NotEqual("Testing...", p.ViewModel.MecmConnectionStatus);
            Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
            Assert.Single(p.Site.Providers);
        }
    }

    // Review 3, D10: a press, the real reconnector and the page together. A press during a background test makes the page show Testing,
    // write the log line and show the notice, with one query of the site.

    [Fact]
    public void APressDuringABackgroundTestShowsTestingOnThePageWithOneQuery()
    {
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();
            var gate = new TaskCompletionSource<MecmQueryResult>();
            p.Site.Answer = () => gate.Task;
            p.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
            using var reconnector = new ConfigMgrReconnector(p.State, p.ViewModel.TestConnectionFromStripAsync);
            var strip = new ContextStripViewModel(p.State, reconnector);
            var said = new List<string>();
            strip.Announced += said.Add;

            var background = reconnector.Nudge()!;
            Assert.Single(p.Site.Providers);
            Assert.DoesNotContain("Testing...", p.ViewModel.LogText);
            var press = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)strip.Systems[0].TestCommand!).ExecuteAsync(null);

            Assert.Equal(ConfigMgrConnectionState.Testing, p.State.ConfigMgr);
            Assert.Contains("ConfigMgr: Testing connection to site P01", p.ViewModel.LogText);
            Assert.Single(p.Site.Providers);

            gate.SetResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));
            await background;
            await press;

            Assert.Equal(ConfigMgrConnectionState.Failed, p.State.ConfigMgr);
            Assert.Contains("ConfigMgr: Connection failed", p.ViewModel.LogText);
            Assert.Single(p.Snackbar.Shown);
            Assert.Single(p.Site.Providers);
            Assert.Single(said);
        }
    }
}
