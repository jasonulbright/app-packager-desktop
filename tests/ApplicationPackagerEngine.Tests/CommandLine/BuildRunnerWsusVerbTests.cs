using System.Text.Json.Nodes;
using ApplicationPackagerBuild;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Workbench;
using ApplicationPackagerEngine.Services.Wsus;
using ApplicationPackagerEngine.Tests.Wsus;
using ApplicationPackagerUI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ApplicationPackagerEngine.Tests.CommandLine;

/// <summary>The --wsus verbs run against a stand-in WSUS client and a throwaway data root.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
[Trait("Tier", "Full")]
public sealed class BuildRunnerWsusVerbTests : IDisposable
{
    private static readonly Guid First = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid Second = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000003");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-cli-wsus-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _saved = [];
    private readonly List<string> _info = [];
    private readonly List<string> _errors = [];

    public BuildRunnerWsusVerbTests()
    {
        foreach (var name in new[] { AppDataPaths.DataRootVariable, WorkbenchPaths.DataRootVariable, SettingsService.LauncherSiteCodeVariable, SettingsService.LauncherProviderVariable })
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
        Environment.SetEnvironmentVariable(WorkbenchPaths.DataRootVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherProviderVariable, null);
        Directory.CreateDirectory(AppDataPaths.Root);
        File.WriteAllText(SettingsService.SettingsPath, new JsonObject
        {
            ["SiteCode"] = "", ["SiteCodeSaved"] = true, ["ProviderMachine"] = "", ["FileShareRoot"] = "",
            ["DownloadRoot"] = Path.Combine(_root, "dl"), ["FirstRunCompleted"] = true
        }.ToJsonString());
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        TestCleanup.DeleteDirectory(_root);
    }

    private sealed class Output(BuildRunnerWsusVerbTests owner) : IBuildOutput
    {
        void IBuildOutput.Info(string line) => owner._info.Add(line);
        void IBuildOutput.Error(string line) => owner._errors.Add(line);
    }

    private static readonly WsusApiStatus ApiPresent = new(true, "10.0", @"C:\Program Files\Update Services\Api\" + WsusApiProbe.AssemblyFileName, "");
    private static readonly WsusApiStatus ApiMissing = new(false, "", "", WsusApiProbe.NotInstalledMessage);

    private static WsusPublishedUpdate Row(string title, Guid id, bool superseded = false, bool expired = false) =>
        new(id.ToString(), title, "Update", "AppPackager:catalog:x/default", "1.0", DateTimeOffset.Now, "2026-10-03 10:00", "Pilot", false, superseded, expired, 2, "Pilot (deadline 2026-12-31 18:00 UTC)");

    private async Task<BuildResult> RunAsync(FakeWsusAdminClient client, WsusApiStatus? api, params string[] args)
    {
        var parsed = BuildArguments.Parse(args);
        Assert.True(parsed.Ok, parsed.Error);
        await using var services = new ServiceCollection()
            .AddPackagerServices()
            .AddSingleton<IBuildOutput>(new Output(this))
            .AddSingleton<IWsusAdminClient>(client)
            .AddSingleton<BuildRunner>()
            .BuildServiceProvider();
        var runner = services.GetRequiredService<BuildRunner>();
        runner.WsusProbe = () => api ?? ApiPresent;
        return await runner.RunAsync(parsed.Options!, CancellationToken.None);
    }

    [Fact]
    public async Task ListPrintsOneLinePerUpdateAndWritesTheCsvFile()
    {
        var csv = Path.Combine(_root, "out.csv");
        var client = new FakeWsusAdminClient { Updates = [Row("Tool 1", First), Row("Tool 0", Second, superseded: true)] };

        var result = await RunAsync(client, null, "--wsus", "list", "--wsus-server", "wsus01.contoso.com", "--csv", csv, "--all-publishers");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("list", result.WsusVerb);
        Assert.Contains("List:True", client.Calls);
        Assert.Contains("2 update(s).", _info);
        Assert.Contains($"{First} | revision 2 | Tool 1 | approved for: Pilot (deadline 2026-12-31 18:00 UTC) | current", _info);
        Assert.Contains(_info, l => l.EndsWith("| superseded") && l.Contains("Tool 0"));
        Assert.Contains("Revision", File.ReadAllText(csv));
        Assert.Contains($"List written to {csv}", _info);
        Assert.Equal(["WsusVerb      : list", "ExitCode      : 0"], result.SummaryLines());
    }

    [Fact]
    public async Task ApproveSendsTheDeadlineAndTheApprovalGroupAndPrintsTheResult()
    {
        var client = new FakeWsusAdminClient();

        var result = await RunAsync(client, null, "--wsus", "approve", "--package-id", $"{First},{Second}", "--deadline", "2026-12-31 18:00",
            "--wsus-server", "wsus01.contoso.com", "--wsus-approval-group", "Pilot");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("SetState:Approve:Pilot", client.Calls);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 18, 0, 0, TimeSpan.Zero), client.LastDeadline);
        Assert.Contains("Approve: 2 of 2 update(s) done.", _info);
        Assert.Empty(_errors);
    }

    [Fact]
    public async Task ApproveRemovalRunsAsAnApprovalForRemoval()
    {
        var client = new FakeWsusAdminClient();

        await RunAsync(client, null, "--wsus", "approve-removal", "--package-id", First.ToString(), "--wsus-server", "wsus01.contoso.com", "--wsus-approval-group", "Pilot");

        Assert.Contains("SetState:ApproveRemoval:Pilot", client.Calls);
        Assert.Contains("Approve for removal: 1 of 1 update(s) done.", _info);
    }

    [Fact]
    public async Task ApproveWithoutAGroupIsRefusedBeforeAnyServerCall()
    {
        var client = new FakeWsusAdminClient();

        var result = await RunAsync(client, null, "--wsus", "approve", "--package-id", First.ToString(), "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith("Approve needs a computer group", Assert.Single(_errors));
        Assert.DoesNotContain(client.Calls, c => c.StartsWith("SetState", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("decline", "Decline")]
    [InlineData("expire", "Expire")]
    [InlineData("remove", "Remove")]
    public async Task EachVerbRunsItsAction(string verb, string action)
    {
        var client = new FakeWsusAdminClient();

        var result = await RunAsync(client, null, "--wsus", verb, "--package-id", First.ToString(), "--yes", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"SetState:{action}:", client.Calls);
        Assert.Contains($"{action}: 1 of 1 update(s) done.", _info);
    }

    [Fact]
    public async Task ARemovedUpdateWithAFolderThatStaysSetsTheExitCodeAndSaysSo()
    {
        var client = new FakeWsusAdminClient { StateResult = id => new WsusItemResult(id.ToString(), "Tool 2", true, WsusMessages.PackageFolderNotDeleted("Access is denied."), true) };

        var result = await RunAsync(client, null, "--wsus", "remove", "--package-id", First.ToString(), "--yes", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Remove: 1 of 1 update(s) done.", _info);
        Assert.Contains("package folder on the server was not deleted", Assert.Single(_errors));
    }

    [Fact]
    public async Task AFailedUpdateSetsTheExitCodeAndNamesTheUpdate()
    {
        var client = new FakeWsusAdminClient { StateResult = id => new WsusItemResult(id.ToString(), "Tool 2", id == First, id == First ? "" : "still referenced") };

        var result = await RunAsync(client, null, "--wsus", "decline", "--package-id", $"{First},{Second}", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Decline: 1 of 2 update(s) done.", _info);
        Assert.Equal("Tool 2: still referenced", Assert.Single(_errors));
    }

    [Fact]
    public async Task ExpireSupersededExpiresOnlyTheSupersededUpdatesThatAreNotExpired()
    {
        var gone = Guid.NewGuid();
        var client = new FakeWsusAdminClient { Updates = [Row("Current", First), Row("Old", Second, superseded: true), Row("Gone", gone, superseded: true, expired: true)] };
        var ids = new List<Guid>();
        client.StateResult = id => { ids.Add(id); return new WsusItemResult(id.ToString(), "Old", true, ""); };

        var result = await RunAsync(client, null, "--wsus", "expire-superseded", "--yes", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal([Second], ids);
        Assert.Contains("SetState:Expire:", client.Calls);
    }

    [Fact]
    public async Task ExpireSupersededWithNothingToExpireCallsNoStateChange()
    {
        var client = new FakeWsusAdminClient { Updates = [Row("Current", First)] };

        var result = await RunAsync(client, null, "--wsus", "expire-superseded", "--yes", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("No superseded update is left to expire.", _info);
        Assert.DoesNotContain(client.Calls, c => c.StartsWith("SetState", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CleanUpPrintsTheSummaryAndAFailedFolderSetsTheExitCode()
    {
        var good = new FakeWsusAdminClient { Cleanup = new WsusCleanupResult("wsus01", true, "", 0, 0, true, "", [new WsusCleanupFolder("a", true, false, "")]) };
        var bad = new FakeWsusAdminClient { Cleanup = new WsusCleanupResult("wsus01", true, "", 0, 0, true, "", [new WsusCleanupFolder("a", false, false, "in use")]) };

        var okResult = await RunAsync(good, null, "--wsus", "clean-up", "--yes", "--wsus-server", "wsus01.contoso.com");
        var failedResult = await RunAsync(bad, null, "--wsus", "clean-up", "--yes", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(0, okResult.ExitCode);
        Assert.Equal(1, failedResult.ExitCode);
        Assert.Contains(_info, l => l.Contains("1 not deleted (a: in use)"));
    }

    [Fact]
    public async Task AServerFailureIsReportedWithTheVerbAndSetsTheExitCode()
    {
        var client = new FakeWsusAdminClient { Failure = new WsusOperationException(WsusErrorKinds.ApiMissing, "No connection.") };

        var result = await RunAsync(client, null, "--wsus", "list", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("WSUS list failed: No connection.", Assert.Single(_errors));
    }

    [Fact]
    public async Task WithoutTheWsusApiAVerbIsRefusedBeforeAnyServerCall()
    {
        var client = new FakeWsusAdminClient();

        var result = await RunAsync(client, ApiMissing, "--wsus", "list", "--wsus-server", "wsus01.contoso.com");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("WSUS publishing is unavailable: " + WsusApiProbe.NotInstalledMessage, Assert.Single(_errors));
        Assert.Empty(client.Calls);
    }

    [Theory]
    [InlineData("list", "ListLines")]
    public void ActionOfRefusesAVerbThatChangesNoUpdate(string verb, string _)
    {
        Assert.Throws<ArgumentException>(() => WsusVerbLines.ActionOf(verb));
        Assert.Equal("Expire", WsusVerbLines.ActionOf("expire-superseded"));
        Assert.Equal("ApproveRemoval", WsusVerbLines.ActionOf("approve-removal"));
    }

    [Fact]
    public void ListLinesNameTheStateOfEachRowAndNoneWhenNotApproved()
    {
        var lines = WsusVerbLines.ListLines([new WsusPublishedUpdate("id", "T", "Update", "tag", "1.0", null, "", "", true, true, true, 1)]).ToList();

        Assert.Equal("1 update(s).", lines[0]);
        Assert.Equal("id | revision 1 | T | approved for: none | declined, superseded, expired", lines[1]);
    }
}
