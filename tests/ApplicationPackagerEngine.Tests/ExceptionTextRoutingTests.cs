using System.Text.Json;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Wsus;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Review 11 of Q-223: the text of an exception does not reach a log or a screen of the publish flow, a connection test or an import. The line says the type of the
/// exception and one fixed sentence. A sentence that the app wrote itself is written as it is, and is never read as the reason of a site query.
/// </summary>
public sealed class ExceptionTextRoutingTests
{
    private const string Marker = "Zq7Marker";

    private sealed class ThrowingPublisher(Func<Exception> failure) : IWsusPublisher
    {
        public Task<WsusPublishResult> PublishAsync(StageManifest manifest, string contentFolder, WsusSettings settings,
            Action<string>? onProgress = null, CancellationToken ct = default, string? supportUrl = null) => throw failure();
    }

    private static Task<WsusStepResult> Step(Func<Exception> failure) =>
        WsusPublishStep.RunAsync(new ThrowingPublisher(failure), new StageManifest(), "c:\\x", new WsusSettings());

    // The step of a WSUS publish

    [Theory]
    [InlineData("io")]
    [InlineData("access")]
    [InlineData("operation")]
    [InlineData("server")]
    public async Task AFailedWsusStepNamesTheTypeOfTheExceptionAndNeverItsText(string kind)
    {
        Exception Failure() => kind switch
        {
            "io" => new IOException($"The file C:\\{Marker}\\payload.cab is locked."),
            "access" => new UnauthorizedAccessException($"Access to {Marker} is denied."),
            "operation" => new InvalidOperationException($"{Marker} said no."),
            _ => new WsusOperationException(WsusErrorKinds.Failed, $"WSUS answered {Marker}.", carriesServerText: true)
        };
        var expected = Failure().GetType().Name;

        var step = await Step(Failure);

        Assert.Equal(WsusStepStatus.Failed, step.Status);
        Assert.Equal($"WSUS publish failed. Type {expected}. The step failed.", step.Message);
        Assert.DoesNotContain(Marker, step.Message);
    }

    [Fact]
    public async Task ATextThatMatchesAKnownFailureSelectsAFixedFixAndTheTextIsNotShown()
    {
        var step = await Step(() => new IOException($"The account {Marker} is not a WSUS Administrator."));

        Assert.StartsWith("WSUS publish failed. Type IOException. The step failed. ", step.Message);
        Assert.EndsWith(WsusMessages.MissingRightHint, step.Message);
        Assert.DoesNotContain(Marker, step.Message);
    }

    [Fact]
    public async Task ASentenceThatTheAppWroteIsKeptAsItIs()
    {
        Assert.Equal($"The rule {Marker} has no mapping.", (await Step(() => new WsusRuleException($"The rule {Marker} has no mapping."))).Message);
        Assert.Equal($"The staged file {Marker} changed.", (await Step(() => new WsusPayloadException($"The staged file {Marker} changed."))).Message);
        Assert.Equal($"Approve needs a computer group {Marker}.", (await Step(() => new WsusOperationException(WsusErrorKinds.Input, $"Approve needs a computer group {Marker}."))).Message);
    }

    // The row of a publish

    [Fact]
    public async Task ARowThatThrowsInAnyDestinationLogsTheTypeAndNeverTheTextAndKeepsTheCellsToo()
    {
        var logs = new List<string>();
        var cells = new List<PublishDestinationResult>();
        var set = new DestinationSet(true, true, false).ToTargetName();

        await PublishRowRunner.RunAsync("uid", "1.0", set,
            _ => throw new InvalidOperationException($"The site said {Marker}."),
            () => throw new IOException($"The share {Marker} is gone."),
            logs.Add, CancellationToken.None, null, cells);

        Assert.Equal(2, cells.Count(c => c.Kind == PublishDestinationKind.Failed));
        Assert.DoesNotContain(Marker, string.Join("\n", logs) + string.Join("\n", cells.Select(c => c.Message)));
        Assert.Contains("ERROR: Type InvalidOperationException. The step failed.", logs);
        Assert.Contains("ERROR: Type IOException. The step failed.", logs);
        Assert.Contains(cells, c => c.Destination == OneClickDestinations.ConfigMgr && c.Message == "Type InvalidOperationException. The step failed.");
        Assert.Contains(cells, c => c.Destination == OneClickDestinations.Wsus && c.Message == "Type IOException. The step failed.");
    }

    // The log of a retry and of a failed WSUS step: a sentence of the app is not the reason of a site query

    [Theory]
    [InlineData(PublishDestinationKind.Failed)]
    [InlineData(PublishDestinationKind.Skipped)]
    [InlineData(PublishDestinationKind.Blocked)]
    [InlineData(PublishDestinationKind.NotSupported)]
    public void ARetriedCellThatDidNotPublishLogsItsSentenceAsItIs(PublishDestinationKind kind)
    {
        var line = PackagesViewModel.RetryLogLine("Retry of WSUS for 7-Zip: failed.", new PublishDestinationResult("WSUS", kind, "", "The version 1.0 is on the server already."));

        Assert.Equal("Retry of WSUS for 7-Zip: failed. The version 1.0 is on the server already.", line);
        Assert.DoesNotContain("Code unknown", line);
        Assert.DoesNotContain("The reason is not known", line);
    }

    [Fact]
    public void APublishedCellAddsNothingToTheStatusText() =>
        Assert.Equal("Retry of WSUS for 7-Zip: published.",
            PackagesViewModel.RetryLogLine("Retry of WSUS for 7-Zip: published.", new PublishDestinationResult("WSUS", PublishDestinationKind.Published, "", "The update is on the server.")));

    [Fact]
    public void AFailedWsusStepLogsTheSentenceOfTheStepAsItIs()
    {
        var line = PackagesViewModel.WsusFailedLine("WSUS publish failed. Type IOException. The step failed.");

        Assert.Equal("WSUS publish FAILED. WSUS publish failed. Type IOException. The step failed.", line);
        Assert.DoesNotContain("Code unknown", line);
    }

    // Discover and the connection tests

    private static DiscoveryRunner Runner(Func<Exception> failure, AppSettings settings) =>
        new(new FakeDiscoveryService { Answer = (_, _) => throw failure() }, () => settings, _ => { },
            _ => Task.FromResult<IReadOnlyList<DiscoveryPackager>>([]),
            _ => Task.FromResult<IReadOnlyList<CmSiteDrive>>([]),
            launcherProvider: () => null);

    private static AppSettings Configured() => new()
    {
        SiteCode = "MCM",
        ProviderMachine = "cm01.contoso.com",
        Systems = new SystemsInUse { ConfigMgr = true }
    };

    [Fact]
    public async Task TheTestConnectionOfAnUnexpectedErrorNamesTheTypeAndNeverTheText()
    {
        var outcome = await Runner(() => new InvalidDataException($"The row {Marker} is broken."), Configured()).TestConnectionAsync(Configured(), CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.Equal("the test failed with an unexpected error (Type InvalidDataException. The step failed.).", outcome.Message);
        Assert.DoesNotContain(Marker, outcome.Message);
    }

    [Fact]
    public async Task ADiscoverScanOfAnUnexpectedErrorNamesTheTypeAndNeverTheText()
    {
        var outcome = await Runner(() => new InvalidDataException($"The row {Marker} is broken."), Configured()).ScanAsync(CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.Contains("(Type InvalidDataException. The step failed.)", outcome.Message);
        Assert.DoesNotContain(Marker, outcome.Message);
    }

    private static string SqlMessage(string json) =>
        DiscoveryService.SqlMessage(JsonDocument.Parse(json).RootElement, new DiscoveryDatabaseTarget("sql01", "CM_MCM"), 45);

    [Fact]
    public void TheMessageOfASqlErrorKeepsTheTypeTheNumbersAndTheStepAndNotTheTextOfTheServer()
    {
        var message = SqlMessage($$"""{"t":"error","types":["SqlException"],"numbers":[18456],"detail":"Login failed for user {{Marker}}.","chain":"SqlException: {{Marker}} | Win32Exception: {{Marker}}","step":"read","rows":0}""");

        Assert.Contains("Error: SqlException 18456.", message);
        Assert.Contains("Step: read", message);
        Assert.DoesNotContain(Marker, message);
    }

    [Fact]
    public void TheMessageOfASignInErrorKeepsTheCodeAndNotTheTextOfWindows()
    {
        var signIn = new SiteDatabaseSignIn(SiteDatabaseAccountKind.WindowsAccount, "CONTOSO\\svc", () => "x");

        foreach (var reason in new[] { "logon", "other" })
        {
            var line = JsonDocument.Parse($$"""{"t":"error","stage":"signin","reason":"{{reason}}","code":1326,"detail":"{{Marker}} logon failure"}""").RootElement;
            var message = signIn.Message(line, "sql01");
            Assert.DoesNotContain(Marker, message);
        }
        Assert.Contains("Windows error 1326", signIn.Message(JsonDocument.Parse("""{"t":"error","stage":"signin","reason":"logon","code":1326,"detail":"x"}""").RootElement, "sql01"));
    }

    // The import and the icon pack

    [Fact]
    public async Task AnIconPackThatCannotBeInstalledNamesTheTypeAndNotTheTextOfTheError()
    {
        var folder = Path.Combine(Path.GetTempPath(), "apd-exc-" + Marker + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var zip = Path.Combine(folder, "pack.zip");
        File.WriteAllBytes(zip, [1, 2, 3]);
        try
        {
            // The file is open without sharing, so the copy of the zip throws an IOException that names the path, and the path holds the marker.
            using var hold = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.None);
            var result = await new IconPackService().InstallFromFileAsync(zip, folder);

            Assert.False(result.Installed);
            Assert.Equal("Icon pack install failed. Type IOException. The step failed.", result.Message);
            Assert.DoesNotContain(Marker, result.Message);
        }
        finally { Directory.Delete(folder, true); }
    }
}
