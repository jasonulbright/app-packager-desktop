using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Inventory;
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

    private sealed class NamedSite(SettingsService settings, Dictionary<string, MecmQueryResult> answers) : MecmQueryService(settings)
    {
        public List<string> Asked { get; } = [];

        public override Task<MecmQueryResult> QueryVersionAsync(string cmName, CancellationToken ct = default, string? arpName = null)
        {
            Asked.Add(cmName);
            return Task.FromResult(answers.TryGetValue(cmName, out var answer) ? answer : MecmQueryResult.NotFound());
        }
    }

    [Fact]
    public async Task CheckConfigMgrAsksForTheEarlierNamesWhenTheSiteHoldsNothingUnderCMName()
    {
        var def = DefinitionFixture.Load("azurepowershell.json");
        var row = PackagerDiscoveryService.DefinitionRow(def, "azurepowershell.json");
        var found = new MecmQueryResult { Status = MecmQueryStatus.Found, SoftwareVersion = "16.0.0" };
        var site = new NamedSite(new SettingsService(), new() { ["Azure PowerShell (Az module, x64)"] = found });

        var result = await site.QueryVersionAsync(row.CMName, row.EarlierNames, CancellationToken.None, row.ArpName);

        Assert.True(result.Found);
        Assert.Equal(["Microsoft Azure PowerShell", "Azure PowerShell (Az module, x64)"], site.Asked);
        // CMName finds it: the earlier names are not asked.
        var current = new NamedSite(new SettingsService(), new() { ["Microsoft Azure PowerShell"] = found });
        Assert.True((await current.QueryVersionAsync(row.CMName, row.EarlierNames, CancellationToken.None, row.ArpName)).Found);
        Assert.Equal(["Microsoft Azure PowerShell"], current.Asked);
        // Nothing found under any name.
        var none = new NamedSite(new SettingsService(), []);
        Assert.False((await none.QueryVersionAsync(row.CMName, row.EarlierNames, CancellationToken.None, row.ArpName)).Found);
        Assert.Equal(3, none.Asked.Count);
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

    private sealed record Parts(PackagesViewModel ViewModel, Site Site, SiteStateService State, SettingsService Settings, FakeSnackbar Snackbar, List<ConfigMgrConnectionState> Seen, FailureLogThrottle Throttle);

    // The page and a reconnector of the test take the one throttle, which resets on the state, as the app composes them (ConfigMgrConnectionRegistration).
    private static Parts Create(Func<TimeSpan>? clock = null)
    {
        var settings = new SettingsService();
        var viewModel = PublishRunKit.Create(settings, new PublishRunKit.Dialogs());
        var site = new Site(settings);
        var state = new SiteStateService(settings.Load, () => true, _ => { }, _ => { });
        var snackbar = new FakeSnackbar();
        PublishRunKit.Set(viewModel, "_mecmQueryService", site);
        PublishRunKit.Set(viewModel, "_siteState", state);
        var throttle = new FailureLogThrottle(state, clock);
        viewModel.FailureLogThrottle = throttle;
        PublishRunKit.Set(viewModel, "_snackbarService", snackbar);
        var seen = new List<ConfigMgrConnectionState>();
        state.Changed += () => seen.Add(state.ConfigMgr);
        return new Parts(viewModel, site, state, settings, snackbar, seen, throttle);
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
        Assert.Contains("Connection failed (background test,", p.ViewModel.LogText);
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
        using var reconnector = new ConfigMgrReconnector(p.State, p.Throttle, p.ViewModel.TestConnectionFromStripAsync, () => now);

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
            Assert.Contains("(operator test, site P01 on cm01.contoso.com). Code ERROR:QUERY_FAILED. The site refused or did not complete the query.", line);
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
        Assert.Contains("(background test, site P01 on cm01.contoso.com). Code unknown. Type InvalidOperationException.", line);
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
            using var reconnector = new ConfigMgrReconnector(p.State, p.Throttle, p.ViewModel.TestConnectionFromStripAsync, log: reconnectorLines.Add);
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

    // The forms in which the text of an exception reaches a line, a screen, a store or a throw. The name of the exception is read from the file, not
    // listed: the name that follows an exception type (a catch, a pattern, a variable, a parameter) in the same file, whatever it is (ioe, oce, cause, boom),
    // and the usual ones that also name a field or a task result (ex, e, err, error, exception, inner*, *Ex, *Exception). A `.Message` of any name is a form too,
    // in the files that write a result, a step or a connection test (see ResultFiles): a result object can wrap the text of an exception.
    private const string UsualExceptionName = @"ex|e|err|error|exception|inner\w*|\w*Ex|\w*Exception";

    private static readonly System.Text.RegularExpressions.Regex DeclaredException =
        new(@"\b(?:[A-Za-z]\w*)?Exception\??\s+([A-Za-z_]\w*)\b");

    private static readonly HashSet<string> NotAName = new(StringComparer.Ordinal) { "when", "is", "as", "and", "or", "not", "in", "by", "of" };

    // The names that the lines declare for an exception: catch (Type name), a pattern (is Type name), a variable or a parameter of an exception type.
    private static HashSet<string> ExceptionNames(IEnumerable<string> lines)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
            foreach (System.Text.RegularExpressions.Match match in DeclaredException.Matches(line))
                if (!NotAName.Contains(match.Groups[1].Value)) names.Add(match.Groups[1].Value);
        return names;
    }

    private static System.Text.RegularExpressions.Regex[] ExceptionTextForms(IEnumerable<string> declared, bool anyMessage)
    {
        var name = "(?:" + string.Join("|", declared.Select(System.Text.RegularExpressions.Regex.Escape).Append(UsualExceptionName)) + ")";
        var forms = new List<System.Text.RegularExpressions.Regex>
        {
            new(@"\.InnerException\b"),
            new(@"\.GetBaseException\("),
            new(@"\b" + name + @"\??\.(?:ToString\(\)|StackTrace|Data\b|Source\b|TargetSite|HelpLink|Message\b)"),
            new(@"\{\s*" + name + @"\s*(?::[^}]*)?\}"),
            new(@"string\.Format\("),
            new(@"[+]\s*" + name + @"\b(?!\s*\.)"),
            new(@"\b" + name + @"\s*[+]"),
            new(@"\bAggregateException\b"),
            new(@"\.Exception\??\.(Message|ToString|InnerException|Flatten|StackTrace)"),
            // The exception passed to any call (a logger, Trace, Debug, Console, an output, Format): the call decides what it writes.
            new(@"[(,]\s*(?![A-Z])" + name + @"\s*[,)](?!\s*=>)")
        };
        if (anyMessage) forms.Add(new(@"\b\w+\??\.Message\b(?!\s*\()"));
        return [.. forms];
    }

    // What stays in a file and writes no text of a failed connection. An entry is pinned to its file, its method and its line, with the exact count: a catch
    // that moves to another method, or a line that changes, stops the test, and so does an entry that no line uses any more, so that someone looks at it. A
    // line that leaks only because it writes the `.Message` of a result (not of an exception that the file declares) names the type of the result and the
    // files that build its message: any other result type with the same line text is not covered.
    private sealed record Allowed(string File, string Method, string Line, int Count, string Reason, string? ResultType = null, string[]? Producers = null);

    private const string Dropped = "the text of the dropped file: its analysis, its save or its staging; the site is not asked";
    private const string VendorCheck = "the text of a vendor check: a download or a feed; the version of the site is another call";
    private const string Staging = "the text of the staging of the installer files; the site is not asked";
    private const string FileWrite = "the text of a file write (an export, a report, a result file); the site is not asked";
    private const string SettingsFile = "the text of a settings file or a download; the site is not asked";
    private const string CodeOnly = "the exception goes to SiteQueryFailure, which keeps the code and the type, or travels as the fault of a task; no text is written";
    private const string AppResult = "the message of a result that the app builds from its own words; every file that builds it is scanned by this test, and no line of them carries the text of an exception unless it is listed";
    private const string DiscoverySentence = "the sentence of the discovery engine: its advice, the codes and the type of the error; the text of the server and of the process is not part of it (DiscoveryService.SqlMessage, SiteDatabaseSignIn.Message, ScriptTail)";
    private const string ServiceSentence = "the sentence of the service that the app composed from fixed words and codes (the administration service client, the Pivots and Scripts session); no text of the server is part of it";
    private const string OwnSentence = "the exception is one that the app throws with its own sentence (a rule, a payload check, an import check); its message is app text";

    private static readonly Allowed[] NotASiteQuery =
    [
        new("ConfigMgrReconnector.cs", "RunAsync", "Log(EffectiveBackground(number, background), ex, null);", 1, CodeOnly + " (Log builds FailureLine)"),
        new("ConfigMgrReconnector.cs", "RunTestNowAsync", "catch (Exception ex) { takeover = Task.FromException(ex); }", 1, CodeOnly),
        new("SiteQueryFailure.cs", "Describe", "var source = string.IsNullOrWhiteSpace(reason) && exception is not null ? exception.Message : reason;", 1,
            "Describe reads the code from the message and keeps the code only"),
        new("SiteQueryFailure.cs", "FailureLine", "$\"ConfigMgr: Connection failed ({(background ? \"background\" : \"operator\")} test, {Place(siteCode, host)}). {Describe(reason, exception)}\";", 1,
            "Describe keeps the code, the type and the sentence of the vocabulary"),
        new("WsusClientContracts.cs", "RunAsync", "return new WsusStepResult(WsusStepStatus.Failed, appSentence ? ex.Message : WsusMessages.PublishFailure(ex), [], []);", 1,
            OwnSentence + "; any other exception gets the type and a fixed sentence (WsusMessages.PublishFailure)"),
        new("WsusClientContracts.cs", "RunAsync", "return refused with { Message = refused.NotSupportedReason + \". \" + ex.Message };", 1, "WsusRefusedException: the refusal of the rules of the app, with its codes"),
        new("WsusMessages.cs", "PublishFailure", "var hint = PublishFailureHint(exception.Message);", 1, "the text selects a fixed hint; it is not part of the result"),
        new("SiteSettingsImport.cs", "TryReadObject", "private static string FailureText(Exception ex) => ex is ImportCheckException ? ex.Message : SiteQueryFailure.SafeFailureLine(ex);", 1,
            OwnSentence + "; any other exception gets the type and a fixed sentence"),
        new("TipTextConverter.cs", "Convert", "return string.Format(culture, parts[0], string.IsNullOrWhiteSpace(text) ? \"this value\" : text);", 1, "the text of a view-model property that a tip shows in a fixed format; no exception text and no site query"),
        new("CveReport.cs", "RunAsync", "output.Error(ex.Message);", 1, "the report writes the error of its own run (a setting, a file); it asks no site"),
        new("PackagesViewModel.cs", "RunCheckLatestOnList", "PersistVendorCheck(p, operationId, source, null, InventoryOutcome.Cancelled, ex.Message);", 1, VendorCheck),
        new("PackagesViewModel.cs", "RunCheckLatestOnList", "PersistVendorCheck(p, operationId, source, null, InventoryOutcome.Failed, ex.Message);", 2, VendorCheck),
        new("PackagesViewModel.cs", "RunCheckLatestOnList", "p.StatusDetail = ex.Message;", 2, VendorCheck),
        new("PackagesViewModel.cs", "RunStageAsync", "_stageFailures[p] = ex.Message;", 2, Staging),
        new("PackagesViewModel.cs", "RunStageAsync", "if (StagingRootGuard.IsBlockedText(ex.Message)) stagingBlock = ex.Message;", 1, Staging),
        new("PackagesViewModel.cs", "StageBeforePublishAsync", "return new StageAttempt(null, ex.Message);", 1, Staging),
        new("SettingsViewModel.cs", "DownloadContentPrepAsync", "ContentPrepStatus = $\"Download failed: {ex.Message}\";", 1, SettingsFile),
        new("SettingsViewModel.cs", "DownloadContentPrepAsync", "_snackbarService.Show(\"Content Prep Tool\", ex.Message,", 1, SettingsFile),
        new("SettingsViewModel.cs", "ImportFromPowerShell", "_snackbarService.Show(\"Import\", \"The settings were not imported. \" + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,", 1, SettingsFile),
        new("SettingsViewModel.cs", "OpenReleases", "_snackbarService.Show(\"Releases\", ex.Message,", 1, SettingsFile),
        new("SettingsViewModel.cs", "SaveApplicationGridLayout", "_snackbarService.Show(\"Settings\", \"The column layout was not saved. \" + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,", 1, SettingsFile),
        new("SettingsViewModel.cs", "SaveSettings", "_snackbarService.Show(\"Settings\", \"The settings were not saved. \" + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,", 1, SettingsFile),
        new("SettingsViewModel.cs", "SetColumnVisible", "_snackbarService.Show(\"Settings\", \"The column choice was not saved. \" + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,", 1, SettingsFile),
        new("SettingsViewModel.cs", "WriteProfileFields", "_snackbarService.Show(\"Settings\", \"The Workbench profile fields were not saved. \" + ex.Message, Wpf.Ui.Controls.ControlAppearance.Danger,", 1, SettingsFile)
    ];

    // The bulk of the list: the lines of the remaining files, one line of data each (ExceptionTextAllowlist.Entries), pinned the same way. The reason is one true
    // statement for all of them, with the folder of the file: the text is the text of an exception of that code (an operation, a file, a download, a screen action),
    // it is not the text of the status of the site connection (that path goes through SiteQueryFailure and is covered by the rules above), and it is not routed
    // through SafeFailureLine yet.
    private static string BulkReason(string folder) =>
        $"the text of an exception inside {folder} (an operation, a file, a download or a screen action of that code); it is not the status of the site connection; it is not routed through SafeFailureLine yet, and stays listed so that a change of the line is seen";

    private static readonly Allowed[] ResultTypes =
    [
        new("BuildRunner.cs", "PublishWsusAsync", "else if (!step.Ok) output.Error($\"WSUS publish failed: {step.Message}\");", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("BuildRunner.cs", "PublishWsusAsync", "result.Wsus = new BuildWsusOutcome(step.Ok, step.PackageId, step.Status.ToString(), step.Warnings, step.Message);", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("BuildRunner.cs", "ApplyStateAsync", "foreach (var failed in outcomes.Where(r => !r.Ok)) output.Error($\"{(failed.Title.Length > 0 ? failed.Title : failed.Id)}: {failed.Message}\");", 1, AppResult, "WsusItemResult", ["WsusAdminClient.cs", "WsusAdapterRunner.cs", "WsusLifecycle.cs"]),
        new("BuildRunner.cs", "ApplyStateAsync", "foreach (var folder in outcomes.Where(r => r.Ok && r.FolderNotDeleted)) output.Error($\"{(folder.Title.Length > 0 ? folder.Title : folder.Id)}: {folder.Message}\");", 1, AppResult, "WsusItemResult", ["WsusAdminClient.cs", "WsusAdapterRunner.cs", "WsusLifecycle.cs"]),
        new("BuildRunner.cs", "ResultLines", "foreach (var done in outcomes.Where(o => o.Ok && !o.FolderNotDeleted && o.Message.Length > 0)) yield return $\"{(done.Title.Length > 0 ? done.Title : done.Id)}: {done.Message}\";", 1, AppResult, "WsusItemResult", ["WsusAdminClient.cs", "WsusAdapterRunner.cs", "WsusLifecycle.cs"]),
        new("WsusMessages.cs", "CleanupSummary", "folders += $\", {result.FoldersFailed} not deleted ({string.Join(\" | \", result.Folders.Where(f => !f.Deleted && !f.Skipped).Select(f => $\"{f.Name}: {f.Message}\"))})\";", 1, AppResult, "WsusCleanupFolder", ["WsusAdminClient.cs", "WsusAdapterRunner.cs", "WsusLifecycle.cs"]),
        new("DiscoveryRunner.cs", "RunAsync", "log(LogPrefix + outcome.Message);", 1, DiscoverySentence, "DiscoveryScanOutcome", ["DiscoveryRunner.cs", "DiscoveryService.cs", "SiteDatabaseSignIn.cs"]),
        new("DiscoveryRunner.cs", "RunAsync", "status(LogPrefix + outcome.Message);", 1, DiscoverySentence, "DiscoveryScanOutcome", ["DiscoveryRunner.cs", "DiscoveryService.cs", "SiteDatabaseSignIn.cs"]),
        new("IconPackService.cs", "InstallFromFileAsync", "? result with { Message = result.Message + note }", 1, AppResult, "IconPackInstallResult", ["IconPackService.cs"]),
        new("MainWindow.xaml.cs", "ShowSiteResult", "ShowSiteMessage(result.Message, result.Succeeded ? ControlAppearance.Success : ControlAppearance.Caution);", 1, AppResult, "SiteSwitchResult", ["SiteManager.cs"]),
        new("OneClickPlanner.cs", "SuccessDetail", "step.Warnings.Count > 0 ? step.Message : WsusPublishService.UpdatesOnlySentence;", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("OneClickPlanner.cs", "WsusResult", "WsusStepStatus.Refused => (step.NotSupportedReason, step.Message, \"\", false, false),", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("OneClickPlanner.cs", "WsusResult", "_ => (string.IsNullOrWhiteSpace(step.Message) ? \"failed\" : \"failed: \" + step.Message, step.Message, \"\", false, false)", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("OneClickRowRunner.cs", "RunAsync", "log(\"WSUS publish: \" + step.Message);", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PackagerExecutionService.cs", "PublishWsusAsync", "detail = step.Message;", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PackagerExecutionService.cs", "RecordWsusOutcome", "step.PackageId, FirstNonBlank(manifest?.BuildId, snapshot?.BuildId), operationId, at, step.Message, onOutputLine);", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PackagerExecutionService.cs", "RunPostPackageStepsAsync", "ApplicationPackagerEngine.Services.Supersedence.SupersedenceStepStatus.NotApplied => $\"Supersedence not applied   : {supersedenceResult.Message}\",", 1, AppResult, "SupersedenceStepResult", ["SupersedenceStep.cs", "IntuneSupersedenceFlow.cs"]),
        new("PackagerExecutionService.cs", "RunPostPackageStepsAsync", "_ => $\"Supersedence               : {supersedenceResult.Message}\"", 1, AppResult, "SupersedenceStepResult", ["SupersedenceStep.cs", "IntuneSupersedenceFlow.cs"]),
        new("PackagesViewModel.Discover.cs", "TestDiscoveryConnectionAsync", "AddLogLine(DiscoveryRunner.LogPrefix + \"test connection: \" + outcome.Message);", 1, DiscoverySentence, "DiscoveryScanOutcome", ["DiscoveryRunner.cs", "DiscoveryService.cs", "SiteDatabaseSignIn.cs"]),
        new("PackagesViewModel.Discover.cs", "TestDiscoveryConnectionAsync", "var text = outcome.Ok ? outcome.Message : DiscoveryRunner.LogPrefix + outcome.Message;", 1, DiscoverySentence, "DiscoveryScanOutcome", ["DiscoveryRunner.cs", "DiscoveryService.cs", "SiteDatabaseSignIn.cs"]),
        new("PackagesViewModel.Retry.cs", "RetryLogLine", "statusText + (cell.Message.Length > 0 && cell.Kind != PublishDestinationKind.Published ? \" \" + cell.Message : \"\");", 1, AppResult, "PublishDestinationResult", ["PublishRowRunner.cs", "PublishRowResult.cs", "OneClickRowRunner.cs"]),
        new("PackagesViewModel.cs", "PublishHeldAsync", "AddLogLine(WsusFailedLine(wsusStep?.Message ?? run.Result.For(OneClickDestinations.Wsus)?.Message));", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PackagesViewModel.cs", "ReviewIntuneCompatibilityAsync", "lines.Add($\"{reviewed}: [{f.Severity}] {f.Code} - {f.Message}\");", 1, AppResult, "IntuneCompatibilityFinding", ["IntuneCompatibilityFindings.cs"]),
        new("PublishRowOutcome.cs", "For", "? new(PublishRowOutcomeKind.Success, status + \", warning\", true, wsus.Message)", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PublishRowOutcome.cs", "For", "if (wsus.Refused) return new(PublishRowOutcomeKind.NotSupported, wsus.NotSupportedReason, false, wsus.Message);", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PublishRowOutcome.cs", "For", "return new(PublishRowOutcomeKind.Failed, \"Publish error\", false, wsus.Message);", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PublishRowResult.cs", "FromWsus", "WsusStepStatus.Failed => new(name, PublishDestinationKind.Failed, \"\", step.Message, id),", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PublishRowResult.cs", "FromWsus", "WsusStepStatus.Published or WsusStepStatus.AlreadyPublished => new(name, PublishDestinationKind.Published, \"\", step.Message, id),", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PublishRowResult.cs", "FromWsus", "WsusStepStatus.Refused => new(name, PublishDestinationKind.NotSupported, \"\", step.Message, id),", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PublishRowResult.cs", "FromWsus", "_ => new(name, PublishDestinationKind.Skipped, \"\", step.Message, id)", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("PublishRunService.cs", "PublishWsusRowAsync", "log(\"WSUS publish: \" + step.Message);", 1, AppResult, "WsusStepResult", ["WsusClientContracts.cs", "WsusPublishService.cs", "PackagerExecutionService.cs", "PublishRunService.cs"]),
        new("SettingsViewModel.cs", "DownloadIconPackAsync", "\"Icon Pack\", result.Message,", 1, AppResult, "IconPackInstallResult", ["IconPackService.cs"]),
        new("SettingsViewModel.cs", "ImportFromPowerShell", "_snackbarService.Show(\"Import\", result.Message, result.Written ? Wpf.Ui.Controls.ControlAppearance.Success : Wpf.Ui.Controls.ControlAppearance.Secondary,", 1, AppResult, "PowerShellImportResult", ["PowerShellImportFlow.cs"]),
        new("SettingsViewModel.cs", "InstallIconPackFromFileAsync", "\"Icon Pack\", result.Message,", 1, AppResult, "IconPackInstallResult", ["IconPackService.cs"]),
        new("SettingsViewModel.cs", "SaveSettings", ": result.Message,", 1, AppResult, "SiteSwitchResult", ["SiteManager.cs"]),
        new("SettingsViewModel.cs", "SaveSettings", "? result.Message + \" Review the settings of this site and save again if you changed anything.\"", 1, AppResult, "SiteSwitchResult", ["SiteManager.cs"]),
        new("WsusPublishingEditor.cs", "ShowStatus", "CertificateText = status.Message.Contains(\"could not be read\", StringComparison.OrdinalIgnoreCase)", 1, "the text of the WSUS server or its adapter, shown in the WSUS settings, where the operator needs it to repair the server; it is not the status of the site connection; it is not routed through SafeFailureLine yet", "WsusServerStatus", ["WsusAdminClient.cs", "WsusAdapterRunner.cs"]),
        new("WsusPublishingEditor.cs", "ShowStatus", "StatusText = (Check + $\"Connected  -  {status.ServerName}, WSUS {status.Version}, role {status.Role}, {(secure ? \"secure\" : \"unencrypted\")} connection. {status.Message}\").Trim();", 1, "the text of the WSUS server or its adapter, shown in the WSUS settings, where the operator needs it to repair the server; it is not the status of the site connection; it is not routed through SafeFailureLine yet", "WsusServerStatus", ["WsusAdminClient.cs", "WsusAdapterRunner.cs"]),
        new("WsusPublishingEditor.cs", "ShowStatus", "StatusText = Cross + status.Message;", 1, "the text of the WSUS server or its adapter, shown in the WSUS settings, where the operator needs it to repair the server; it is not the status of the site connection; it is not routed through SafeFailureLine yet", "WsusServerStatus", ["WsusAdminClient.cs", "WsusAdapterRunner.cs"])
    ];

    private static readonly Allowed[] Bulk = ParseBulk(ExceptionTextAllowlist.Entries);

    private static Allowed[] ParseBulk(string text)
    {
        var rows = new List<Allowed>();
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            var part = line.Split('|', 5);
            Assert.True(part.Length == 5, "A line of the list has five parts: " + line);
            rows.Add(new Allowed(part[0].Trim(), part[1].Trim(), part[4].Trim().Replace("{pkg}", "c" + "hocolatey", StringComparison.Ordinal), int.Parse(part[2].Trim(), System.Globalization.CultureInfo.InvariantCulture), BulkReason(part[3].Trim())));
        }
        return [.. rows];
    }

    // The calls that keep the code and the type of an exception, and no text: the vocabulary, the failure line, the key of a failure and the page line.
    private static string StripVocabulary(string line) =>
        System.Text.RegularExpressions.Regex.Replace(line,
            @"(?:SiteQueryFailure\.(?:Words|Code|Describe|Safe|FailureLine|SafeFailureLine|RefusalLine)|FailureKey\.Of|QueryFailureLine)\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)", "");

    // True when a line leaks the text of an exception. The names are the ones that the file declares.
    private static bool LeaksExceptionText(string line, IEnumerable<string> declared, bool anyMessage = true) =>
        ExceptionTextForms(declared, anyMessage).Any(form => form.IsMatch(StripVocabulary(line)));

    // The member (method, constructor, property) that holds a line: the last line at the indent of a member that opens one. A local function and a lambda
    // are deeper and belong to their member.
    private static readonly System.Text.RegularExpressions.Regex MemberDeclaration = new(
        @"^ {4}(?!\s)(?:(?:public|private|internal|protected|static|async|override|virtual|sealed|partial|new|unsafe)\s+)*[\w<>\[\],.?()\s]*?(\w+)\s*(?:<[^>]*>)?\s*\(");

    private static readonly string[] NotAMember = ["if", "for", "foreach", "while", "using", "catch", "return", "await", "var", "lock", "switch", "else", "try", "throw", "case", "do"];

    private static string MemberOf(string[] lines, int index)
    {
        for (var i = index; i >= 0; i--)
        {
            var match = MemberDeclaration.Match(lines[i]);
            if (match.Success && !NotAMember.Any(word => lines[i].TrimStart().StartsWith(word, StringComparison.Ordinal)) && !lines[i].TrimEnd().EndsWith(';'))
                return match.Groups[1].Value;
        }
        return "";
    }

    // The files that write the status of the connection, found by content (every file that names the failure, the state, the reconnector or the throttle), and the
    // files that the sweep pins by name. Every other file is scanned too, for the forms that name an exception; the files here and in ResultFiles are also scanned
    // for a `.Message` of any name, because they build or log the message of a result.
    private static readonly string[] ConnectionCode = ["SiteQueryFailure", "SiteStateService", "ConfigMgrReconnector", "FailureLogThrottle"];

    private static readonly string[] PinnedFiles =
    [
        "CveReport.cs", "PackagesViewModel.Retry.cs", "PackagesViewModel.cs", "ConfigMgrReconnector.cs", "SiteStateService.cs", "ContextStripViewModel.cs",
        "SiteQueryFailure.cs", "ConfigMgrConnectionRegistration.cs", "FailureLogThrottle.cs"
    ];

    // The files that build, carry or log the message of a publish step, a discovery test, an import, an icon pack or a site result.
    private static readonly string[] ResultFiles =
    [
        "PublishRunService.cs", "PublishRowRunner.cs", "OneClickRowRunner.cs", "PublishRowResult.cs", "PublishRowOutcome.cs", "OneClickPlanner.cs",
        "PackagesViewModel.Publish.cs", "PackagesViewModel.Discover.cs", "PackagesViewModel.Byo.cs", "DiscoveryRunner.cs", "DiscoveryService.cs",
        "SiteDatabaseSignIn.cs", "IconPackService.cs", "SiteSettingsImport.cs", "SettingsViewModel.cs", "MainWindow.xaml.cs", "WsusClientContracts.cs",
        "WsusMessages.cs", "SiteManager.cs", "BuildRunner.cs", "SiteHygieneLiveService.cs", "PivotsScriptsService.cs", "AdminServiceInventoryReader.cs",
        "AdminServiceClient.cs", "WsusPublishingEditor.cs"
    ];

    [Theory]
    // The first column declares the name of the exception, as a catch of the file does.
    [InlineData("catch (Exception ex) {", "AddLogLine(ex.ToString());", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine($\"failed: {ex}\");", true)]
    [InlineData("Exception error;", "AddLogLine($\"failed: {error:G}\");", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(string.Format(\"failed: {0}\", ex));", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(\"failed: \" + ex);", true)]
    [InlineData("Exception exception;", "AddLogLine(exception + \" failed\");", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(ex.InnerException.Message);", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(ex.InnerException?.ToString());", true)]
    [InlineData("", "catch (AggregateException ag) { x = ag.Message; }", true)]
    [InlineData("", "x = task.Exception.Flatten().Message;", true)]
    [InlineData("", "x = t.Exception?.Message;", true)]
    [InlineData("catch (Exception queryEx) {", "AddLogLine(queryEx.Message);", true)]
    // Review 9: any name of the caught exception, and the base exception.
    [InlineData("catch (InvalidOperationException ioe) {", "AddLogLine(ioe.Message);", true)]
    [InlineData("catch (OperationCanceledException oce) {", "AddLogLine($\"ERROR: {oce.Message}\");", true)]
    [InlineData("catch (ArgumentException ae) {", "x = ae.Message;", true)]
    [InlineData("catch (UnauthorizedAccessException uae) {", "AddLogLine(uae.Message);", true)]
    [InlineData("catch (Exception cause) {", "AddLogLine(cause.Message);", true)]
    [InlineData("catch (Exception cause) {", "AddLogLine($\"{cause}\");", true)]
    [InlineData("catch (Exception cause) {", "AddLogLine(\"x \" + cause);", true)]
    [InlineData("catch (Exception cause) {", "AddLogLine(cause.ToString());", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(ex.GetBaseException().Message);", true)]
    [InlineData("catch (Exception ex) {", "var root = ex.GetBaseException();", true)]
    [InlineData("catch (Exception cause) {", "AddLogLine(cause.GetBaseException().ToString());", true)]
    [InlineData("when (thrown is IOException boom) {", "AddLogLine(boom.Message);", true)]
    [InlineData("void Handle(IOException failure) {", "AddLogLine(failure.Message);", true)]
    // Review 10: the stack, the data, the source, an exception passed to a call, a result that wraps the text, a copy of the text.
    [InlineData("catch (Exception ex) {", "AddLogLine(ex.StackTrace);", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(ex.Data[\"x\"]?.ToString());", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(ex.Source);", true)]
    [InlineData("catch (Exception ex) {", "Trace.WriteLine(ex);", true)]
    [InlineData("catch (Exception cause) {", "Debug.WriteLine(cause);", true)]
    [InlineData("catch (Exception ex) {", "_logger.LogError(ex, \"failed\");", true)]
    [InlineData("catch (Exception ex) {", "output.Error(ex);", true)]
    [InlineData("catch (Exception ex) {", "Console.Error.WriteLine(\"x\", ex);", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(Format(ex));", true)]
    [InlineData("", "AddLogLine(r.Message);", true)]
    [InlineData("", "AddLogLine(wsusStep.Message);", true)]
    [InlineData("catch (Exception ex) {", "var text = ex.Message;", true)]
    [InlineData("catch (Exception ex) {", "x = ex.Message.Trim();", true)]
    [InlineData("catch (Exception ex) {", "throw new InvalidDataException(\"bad\", ex);", true)]
    [InlineData("catch (Exception ex) {", "failure = SiteQueryFailure.Words(ex.Message);", false)]
    [InlineData("catch (Exception cause) {", "failure = SiteQueryFailure.Words(cause.Message);", false)]
    [InlineData("catch (Exception ex) {", "AddLogLine(SiteQueryFailure.Describe(reason, ex));", false)]
    [InlineData("catch (Exception cause) {", "AddLogLine(SiteQueryFailure.Describe(reason, cause));", false)]
    [InlineData("catch (Exception ex) {", "AddLogLine(SiteQueryFailure.FailureLine(true, a, b, reason, ex));", false)]
    [InlineData("catch (Exception ex) {", "var key = FailureKey.Of(a, b, reason, ex);", false)]
    [InlineData("catch (Exception ex) {", "AddLogLine(QueryFailureLine(p.Application, null, ex));", false)]
    [InlineData("catch (Exception ex) {", "AddLogLine(SiteQueryFailure.Safe(skip.Message));", false)]
    [InlineData("catch (Exception) {", "catch (Exception) when (token.IsCancellationRequested) { return null; }", false)]
    [InlineData("", "_ = t.Exception;", false)]
    [InlineData("", "catch (Exception ex) { error = ex; }", false)]
    // Review 11: the helper keeps the type and no text; a `.Message` of a result is a form in the files that write results.
    [InlineData("catch (Exception ex) {", "AddLogLine(SiteQueryFailure.SafeFailureLine(ex));", false)]
    [InlineData("catch (Exception ex) {", "AddLogLine(\"The step failed. \" + SiteQueryFailure.SafeFailureLine(ex));", false)]
    [InlineData("catch (Exception ex) {", "AddLogLine($\"Export failed: {SiteQueryFailure.SafeFailureLine(ex)}\");", false)]
    [InlineData("catch (Exception ex) {", "AddLogLine(\"x \" + ex.Message);", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine(\"One Click: failed: \" + ex.Message);", true)]
    [InlineData("catch (Exception ex) {", "step = new WsusStepResult(WsusStepStatus.Failed, ex.Message, [], []);", true)]
    [InlineData("catch (Exception ex) {", "AddLogLine($\"Stage ERROR: {SiteQueryFailure.SafeFailureLine(ex)} {ex.Message}\");", true)]
    [InlineData("", "AddLogLine(cell.Message);", true)]
    [InlineData("", "log(\"WSUS publish: \" + step.Message);", true)]
    [InlineData("", "StatusText = Cross + status.Message;", true)]
    [InlineData("", "var s = signIn.Message(line, server, mask);", false)]
    // A name that no exception type declares in the file is not an exception.
    [InlineData("var item = Step();", "AddLogLine(item.Count);", false)]
    public void TheSweepRecognisesEveryFormInWhichTheTextOfAnExceptionLeaves(string declaration, string line, bool leaks) =>
        Assert.Equal(leaks, LeaksExceptionText(line, ExceptionNames([declaration, line])));

    [Fact]
    public void AMessageOfAResultIsAFormOnlyInTheFilesThatWriteResultsAndAnExceptionIsAFormEverywhere()
    {
        Assert.True(LeaksExceptionText("AddLogLine(cell.Message);", ExceptionNames([]), anyMessage: true));
        Assert.False(LeaksExceptionText("AddLogLine(cell.Message);", ExceptionNames([]), anyMessage: false));
        Assert.True(LeaksExceptionText("AddLogLine(ex.Message);", ExceptionNames(["catch (Exception ex) {"]), anyMessage: false));
    }

    [Theory]
    [InlineData("catch (InvalidOperationException ioe) {", "ioe")]
    [InlineData("catch (Exception cause) when (cause is not null) {", "cause")]
    [InlineData("} catch (OperationCanceledException oce) {", "oce")]
    [InlineData("if (value is UnauthorizedAccessException uae) return;", "uae")]
    [InlineData("static string Say(Exception failure) =>", "failure")]
    public void TheSweepReadsTheNameOfTheCaughtExceptionFromTheFile(string line, string name) => Assert.Contains(name, ExceptionNames([line]));

    [Fact]
    public void TheSweepDoesNotTakeAKeywordForTheNameOfAnException()
    {
        Assert.Empty(ExceptionNames(["catch (Exception) when (x) {", "if (value is Exception or null) return;", "throw new Exception(\"x\");"]));
    }

    [Fact]
    public void TheSweepFindsTheMemberThatHoldsALine()
    {
        string[] lines =
        [
            "public sealed class C",
            "{",
            "    private int _x;",
            "    public void First()",
            "    {",
            "        try { }",
            "        catch (Exception ex)",
            "        {",
            "            Log(ex.Message);",
            "        }",
            "    }",
            "",
            "    private async Task<int> Second(int a)",
            "    {",
            "        void Local(string s) { Log(s); }",
            "        Log(\"x\");",
            "    }",
            "}"
        ];
        Assert.Equal("First", MemberOf(lines, 8));
        Assert.Equal("Second", MemberOf(lines, 15));
        Assert.Equal("Second", MemberOf(lines, 14));
    }

    [Fact]
    public void NoSourceFileOfTheAppTakesTheTextOfAnExceptionToTheLogTheScreenTheStoreOrAThrowExceptWhereItIsListed()
    {
        // The guard of the sweep. The list of files is the directory, so a file that is written later is in it, and there is no trigger: every .cs file of src is
        // scanned, from its first line to its last. Two rules. A value that can hold the text of a failed query (FailureReason) leaves a file only as a code or as a
        // sentence of the vocabulary. And the text of an exception goes nowhere (a log, a screen, a store, a throw, another call) but into SiteQueryFailure, which keeps the
        // code and the type (Describe, SafeFailureLine). The exception is any name that the file declares for one. In the files of ConnectionCode, PinnedFiles and
        // ResultFiles, a `.Message` of any name counts too. A line that stays is listed with its file, its method, its text and its count, in NotASiteQuery, in the
        // bulk list or in the list of results with their type.
        var src = Path.Combine(ApplicationPackagerEngine.Tests.Compliance.CatalogServiceTests.RepositoryRoot(), "src");
        var files = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToList();
        Assert.True(files.Count > 300, $"{files.Count} files: the list is not the directory.");
        Assert.Contains(files, f => f.EndsWith("CveReport.cs", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith("PublishPlan.cs", StringComparison.Ordinal));
        var allowed = NotASiteQuery.Concat(Bulk).Concat(ResultTypes).ToList();
        var problems = new List<string>();
        var used = new Dictionary<(string File, string Method, string Line), int>();
        var scanned = new List<string>();
        var anyMessageFiles = new List<string>();
        var assignment = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var lines = File.ReadAllLines(file);
            bool IsCode(string line) => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && !line.TrimStart().StartsWith("*", StringComparison.Ordinal);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!IsCode(lines[i])) continue;
                var line = lines[i];
                // Rule 1: FailureReason is the text of the query result. It leaves a file as Words, Code, Describe, Safe, IsPermanent or SiteNotReached of it, or in a log line of QueryFailureLine.
                if (line.Contains("FailureReason", StringComparison.Ordinal) && name != "MecmQueryResult.cs")
                {
                    var rest = System.Text.RegularExpressions.Regex.Replace(line, @"SiteQueryFailure\.\w+\(\s*[\w.]*FailureReason\s*\)", "");
                    rest = System.Text.RegularExpressions.Regex.Replace(rest, @"QueryFailureLine\(\s*[\w.]+,\s*[\w.]*FailureReason\)", "");
                    // The one assignment of the connection test of the page: the value goes to Describe, FailureKey and FailureLine, which keep the code only.
                    if (name == "PackagesViewModel.cs" && System.Text.RegularExpressions.Regex.IsMatch(rest, @"^\s*reason = result\.FailureReason;\s*$"))
                    {
                        assignment++;
                        rest = "";
                    }
                    if (rest.Contains("FailureReason", StringComparison.Ordinal)) problems.Add($"{name}:{i + 1}: {line.Trim()}");
                }
            }
            var text = string.Join("\n", lines);
            scanned.Add(name);
            var anyMessage = PinnedFiles.Contains(name) || ResultFiles.Contains(name) || ConnectionCode.Any(token => text.Contains(token, StringComparison.Ordinal));
            if (anyMessage) anyMessageFiles.Add(name);
            // Rule 2: the whole file. The names of the exceptions are the ones of the whole file.
            var declared = ExceptionNames(lines.Where(IsCode));
            for (var j = 0; j < lines.Length; j++)
            {
                if (!IsCode(lines[j]) || !LeaksExceptionText(lines[j], declared, anyMessage)) continue;
                var onlyByResult = !LeaksExceptionText(lines[j], declared, anyMessage: false);
                var key = (name, MemberOf(lines, j), lines[j].Trim());
                used[key] = used.GetValueOrDefault(key) + 1;
                var entry = allowed.FirstOrDefault(a => (a.File, a.Method, a.Line) == key);
                var where = $"{name}:{j + 1} in {key.Item2}: {lines[j].Trim()}{(onlyByResult ? " [message of a result]" : "")}";
                if (entry is null || used[key] > entry.Count) problems.Add(where);
                else if (onlyByResult && entry.ResultType is null) problems.Add("the entry names no result type: " + where);
            }
        }
        // An entry that no line uses at its count is stale or moved: the list is exact.
        foreach (var entry in allowed)
            if (used.GetValueOrDefault((entry.File, entry.Method, entry.Line)) != entry.Count)
                problems.Add($"allowed entry not found {entry.Count} times: {entry.File} {entry.Method}: {entry.Line}");
        // A result type is a real type with a message, and the files that build its message are real files of the scan.
        var assemblies = new[] { typeof(SiteQueryFailure).Assembly, typeof(PackagesViewModel).Assembly };
        foreach (var entry in allowed.Where(a => a.ResultType is not null))
        {
            var type = assemblies.SelectMany(a => a.GetTypes()).FirstOrDefault(t => t.Name == entry.ResultType);
            if (type is null || type.GetProperty("Message")?.PropertyType != typeof(string)) problems.Add($"the result type {entry.ResultType} has no Message of type string: {entry.File} {entry.Line}");
            foreach (var producer in entry.Producers ?? [])
                if (!scanned.Contains(producer)) problems.Add($"the producer {producer} of {entry.ResultType} is not a scanned file: {entry.File} {entry.Line}");
            if (entry.Producers is not { Length: > 0 }) problems.Add($"the result type {entry.ResultType} names no producer: {entry.File} {entry.Line}");
        }
        Assert.Equal(1, assignment);
        // The scan has every file, the files that write the status of the connection and the files that build a result.
        Assert.All(PinnedFiles, pinned => Assert.Contains(pinned, scanned));
        Assert.All(ResultFiles, result => Assert.Contains(result, anyMessageFiles));
        Assert.Contains("SettingsViewModel.cs", scanned);
        Assert.Contains("MainWindow.xaml.cs", scanned);
        Assert.Contains("DiscoveryRunner.cs", scanned);
        Assert.Contains("PublishRunService.cs", scanned);
        Assert.Contains("IconPackService.cs", scanned);
        Assert.Contains("SiteSettingsImport.cs", scanned);
        Assert.Equal(scanned.Count, files.Count);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.All(allowed, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Reason)));
        Assert.DoesNotContain("string Mask(", File.ReadAllText(Path.Combine(src, "ApplicationPackagerEngine", "Models", "SiteQueryFailure.cs")));
    }

    // Review 6 (M7): a background failure leaves a line, so the sentence "The log has the detail" is true.

    [Fact]
    public async Task ABackgroundTestThatFailsWritesALineWithTheCodeAndNoNotice()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));

        await p.ViewModel.TestConnectionFromStripAsync(background: true);

        Assert.Contains("ConfigMgr: Connection failed (background test, site P01 on cm01.contoso.com). Code ERROR:SITE_DRIVE_FAILED.", p.ViewModel.LogText);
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

    // Review 8, F2 and F3: every failure has its own slot, so two codes that alternate write one line each; the answer of the site clears them, so a
    // failure that comes back writes again; a test of the operator always writes. The time is monotonic and injected. The line has no number of a test.

    [Fact]
    public void ABackgroundFailureWritesOneLineForEachFailureAgainAfterAnAnswerAndAfterTheInterval()
    {
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var mono = TimeSpan.Zero;
            var p = Create(() => mono);
            var code = "ERROR:SITE_DRIVE_FAILED";
            var fail = true;
            p.Site.Answer = () => Task.FromResult(fail ? MecmQueryResult.Failure(code) : MecmQueryResult.NotFound());
            int Lines() => p.ViewModel.LogText.Split('\n').Count(l => l.Contains("Connection failed (background"));
            async Task Background()
            {
                await p.ViewModel.TestConnectionFromStripAsync(background: true);
                mono += TimeSpan.FromMinutes(1);
            }

            // Two codes that alternate: one line each, not one for every change.
            foreach (var next in new[] { "ERROR:SITE_DRIVE_FAILED", "ERROR:QUERY_FAILED", "ERROR:SITE_DRIVE_FAILED", "ERROR:QUERY_FAILED", "ERROR:SITE_DRIVE_FAILED" })
            {
                code = next;
                await Background();
            }
            Assert.Equal(2, Lines());
            Assert.DoesNotMatch(@"test \d", p.ViewModel.LogText);

            // The site answers: the same failure that comes back is a new outage, and it writes.
            fail = false;
            await Background();
            fail = true;
            await Background();
            Assert.Equal(3, Lines());
            await Background();
            Assert.Equal(3, Lines());

            // After the interval the same failure writes again.
            mono += FailureLogThrottle.Interval;
            await Background();
            Assert.Equal(4, Lines());

            // A test that the operator asked for writes its line whatever the last one said.
            await p.ViewModel.TestConnectionFromStripAsync(background: false);
            Assert.Equal(1, p.ViewModel.LogText.Split('\n').Count(l => l.Contains("Connection failed (operator")));
        }
    }

    // Review 8, F3 and F9: the page and the reconnector write the same line and use the same key. A failure that one of them wrote is not written again by the other.

    // Review 9, F2: the query of a run that proves the site is an answer of the site, as the test of the page is.

    [Fact]
    public async Task AFailureThatComesBackAfterTheQueryOfARunProvedTheSiteWritesItsLineAgain()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create(() => TimeSpan.Zero);
        p.Site.Answer = () => Task.FromResult(MecmQueryResult.Failure("ERROR:SITE_DRIVE_FAILED"));
        int Lines() => p.ViewModel.LogText.Split('\n').Count(l => l.Contains("Connection failed (background"));

        await p.ViewModel.TestConnectionFromStripAsync(background: true);
        await p.ViewModel.TestConnectionFromStripAsync(background: true);
        Assert.Equal(1, Lines());

        // A run asks the site for a version, and the site answers.
        Note(p.ViewModel, MecmQueryResult.NotFound());
        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);

        await p.ViewModel.TestConnectionFromStripAsync(background: true);
        Assert.Equal(2, Lines());
    }

    [Fact]
    public void TheQueryOfARunThatProvesTheSiteResetsTheFailuresAlsoWhenThePageReadsConnectedAlready()
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create(() => TimeSpan.Zero);
        var key = FailureKey.Of("P01", "cm01.contoso.com", "ERROR:SITE_DRIVE_FAILED", null);
        p.ViewModel.MecmConnectionStatus = "Connected";
        // The reconnector wrote a failure of its own: the shared state reads Failed, the status of the page still reads Connected.
        Assert.True(p.Throttle.ShouldWrite(key));
        p.State.SetConfigMgrConnection(ConfigMgrConnectionState.Failed, "The site did not answer.");
        Assert.False(p.Throttle.ShouldWrite(key));

        Note(p.ViewModel, MecmQueryResult.NotFound());

        Assert.Equal(ConfigMgrConnectionState.Connected, p.State.ConfigMgr);
        Assert.True(p.Throttle.ShouldWrite(key));
    }

    [Fact]
    public void ThePageAndTheReconnectorShareOneKeyAndOneFormatOfTheLine()
    {
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();
            var thrown = new InvalidOperationException("ERROR:SITE_DRIVE_FAILED Zq7Marker");
            p.Site.Answer = () => throw thrown;
            var reconnectorLines = new List<string>();
            using var reconnector = new ConfigMgrReconnector(p.State, p.Throttle, _ => throw thrown, log: reconnectorLines.Add);

            // The reconnector writes first (a test that it ran itself, with an exception); the page then finds the same failure written.
            await reconnector.TestNowAsync();
            await p.ViewModel.TestConnectionFromStripAsync(background: true);
            Assert.Single(reconnectorLines);
            Assert.DoesNotContain("Connection failed (background", p.ViewModel.LogText);

            // The operator test of the page writes its own line, and the two lines have one format.
            await p.ViewModel.TestConnectionFromStripAsync(background: false);
            var pageLine = Assert.Single(p.ViewModel.LogText.Split('\n').Where(l => l.Contains("Connection failed (operator")));
            Assert.EndsWith(reconnectorLines[0], pageLine.Trim());
            Assert.DoesNotContain(Marker, pageLine);
        }
    }

    // Review 8, F13: the takeover acts only on a running test of the page. A test that ended (the service is not free yet) is not asked again.

    [Fact]
    public void ATakeoverOfATestThatHasEndedStartsNoSecondQueryAndShowsNoTesting()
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

            await p.ViewModel.TakeOverConnectionTestFromStripAsync();

            Assert.Empty(p.Site.Providers);
            Assert.NotEqual("Testing...", p.ViewModel.MecmConnectionStatus);
            Assert.DoesNotContain("Testing connection", p.ViewModel.LogText);
            Assert.DoesNotContain(ConfigMgrConnectionState.Testing, p.Seen);
        }
    }

    [Fact]
    public void ATakeoverWithNoTestOnThePageStartsNoQuery()
    {
        StaTestHelper.Run(() => Run().GetAwaiter().GetResult());
        async Task Run()
        {
            using var scope = SiteContext.Scope(null, _root);
            var p = Create();

            await p.ViewModel.TakeOverConnectionTestFromStripAsync();

            Assert.Empty(p.Site.Providers);
            Assert.DoesNotContain(ConfigMgrConnectionState.Testing, p.Seen);
        }
    }

    // Review 7, F1: the store of a check of a run keeps the code, the type and the sentence, and no text of the failure.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACheckOfARunThatFailsStoresTheCodeAndNoTextOfTheFailureInTheInventory(bool throws)
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        var inventory = new ApplicationInventoryService(Path.Combine(_root, "inventory-" + throws + ".db"));
        PublishRunKit.Set(p.ViewModel, "_inventory", inventory);
        PublishRunKit.Set(p.ViewModel, "_inventoryProjection", new ApplicationInventoryProjection(inventory));
        var row = new PackagerInfo { Uid = "uid-1", Application = "Contoso App", CMName = "Contoso App", IsSelected = true };
        p.ViewModel.Packagers.Add(row);
        p.Site.Answer = () => throws
            ? throw new InvalidOperationException($"Logon failed https://svc:Pa#ss1{Marker}@cm01/x")
            : Task.FromResult(MecmQueryResult.Failure($"ERROR:QUERY_FAILED password=Hunter2 {Marker}"));

        await (Task<bool>)typeof(PackagesViewModel).GetMethod("RunCheckMecmAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(p.ViewModel, [new List<PackagerInfo> { row }, false])!;

        var state = inventory.GetEnvironmentState("uid-1", InventoryEnvironmentIdentity.ConfigMgr("P01", "cm01.contoso.com"));
        Assert.NotNull(state);
        Assert.Equal(InventoryOutcome.Failed, state!.LastAttemptOutcome);
        Assert.StartsWith(throws ? "Code unknown. Type InvalidOperationException." : "Code ERROR:QUERY_FAILED.", state.LastAttemptDetail);
        Assert.DoesNotContain(Marker, state.LastAttemptDetail);
        Assert.DoesNotContain("Hunter2", state.LastAttemptDetail);
        Assert.DoesNotContain("Logon", state.LastAttemptDetail);
        var operation = Assert.Single(inventory.GetOperations("uid-1"));
        Assert.DoesNotContain(Marker, operation.Detail);
        Assert.DoesNotContain("Hunter2", operation.Detail);
        Assert.DoesNotContain(Marker, p.ViewModel.LogText);
        Assert.DoesNotContain("Logon", p.ViewModel.LogText);
    }

    // Review 7, F2: the publish plan and the retry note of an unreadable site name the code and the type, and no text of the failure.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFactOfAnUnreadableSiteHasTheCodeAndNoTextOfTheFailure(bool throws)
    {
        using var scope = SiteContext.Scope(null, _root);
        var p = Create();
        var row = new PackagerInfo { Uid = "uid-1", Application = "Contoso App", CMName = "Contoso App" };
        p.Site.Answer = () => throws
            ? throw new InvalidOperationException($"Logon failed https://svc:Pa#ss1{Marker}@cm01/x")
            : Task.FromResult(MecmQueryResult.Failure($"ERROR:QUERY_FAILED password=Hunter2 {Marker}"));

        var fact = await (Task<ConfigMgrFact?>)typeof(PackagesViewModel).GetMethod("ReadConfigMgrFactAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(p.ViewModel, [row, CancellationToken.None])!;

        Assert.NotNull(fact);
        Assert.Equal(ConfigMgrFactKind.Unreadable, fact!.Kind);
        Assert.StartsWith(throws ? "Code unknown. Type InvalidOperationException." : "Code ERROR:QUERY_FAILED.", fact.Detail);
        Assert.DoesNotContain(Marker, fact.Detail);
        Assert.DoesNotContain("Hunter2", fact.Detail);
        Assert.DoesNotContain("Logon", fact.Detail);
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
            using var reconnector = new ConfigMgrReconnector(p.State, p.Throttle, p.ViewModel.TestConnectionFromStripAsync, takeOver: p.ViewModel.TakeOverConnectionTestFromStripAsync);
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
