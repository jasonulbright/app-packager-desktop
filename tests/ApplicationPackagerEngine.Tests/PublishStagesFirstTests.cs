using System.Reflection;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Workbench;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Workbench;
using ApplicationPackagerEngine.Services.Wsus;
using ApplicationPackagerEngine.Tests.AddFromInstaller;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The publish review says "Stage and package", so a publish stages an application that has no stage, and publishes nothing of one that
/// does not stage. The stage here is real: a definition with a saved installer stages version 4.5.6.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class PublishStagesFirstTests : IDisposable
{
    private readonly WorkbenchTestRoot _t = new();
    private readonly AddFromInstallerTestBed _bed = new();
    private readonly Dictionary<string, string?> _saved = [];

    public PublishStagesFirstTests()
    {
        foreach (var name in new[] { AppDataPaths.DataRootVariable, WorkbenchPaths.DataRootVariable })
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _t.NewFolder("appdata"));
        Environment.SetEnvironmentVariable(WorkbenchPaths.DataRootVariable, _t.Store.DataRoot);
        var settings = new SettingsService();
        var s = settings.Load();
        s.DownloadRoot = _t.NewFolder("downloads");
        s.Wsus.ServerName = "wsus01.contoso.com";
        // The review of the install settings is a window of the app. These runs take the saved values.
        s.SkipConfigReview = true;
        settings.SaveOperatorEdit(s);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        _bed.Dispose();
        _t.Dispose();
    }

    private sealed class CountingPublisher : IWsusPublisher
    {
        public List<string> Versions { get; } = [];

        public Task<WsusPublishResult> PublishAsync(StageManifest manifest, string contentFolder, WsusSettings settings,
            Action<string>? onProgress = null, CancellationToken ct = default, string? supportUrl = null)
        {
            Versions.Add(manifest.SoftwareVersion);
            return Task.FromResult(new WsusPublishResult(Guid.NewGuid(), "Contoso Tool", WsusPublishOutcome.Published, "", [], [], [],
                "published", WsusRuleSource.Detection, []));
        }
    }

    private static PackagerExecutionService Execution()
    {
        var settings = new SettingsService();
        return new PackagerExecutionService(settings, ProfileStageFixture.Service(),
            new IntuneDeploymentService(settings), new DeploymentConditionsService(settings));
    }

    private async Task<PackagerInfo> RowAsync(string latest)
    {
        var service = _bed.Real();
        var analyzed = await service.AnalyzeAsync(_bed.Msi(), new Progress<string>(), CancellationToken.None);
        var saved = await service.SaveAsync(analyzed, new Services.AddFromInstaller.AddSaveOptions(DefinitionsFolder: _bed.Definitions), CancellationToken.None);
        return new PackagerInfo
        {
            Uid = saved.DefinitionId, Application = "Contoso Tool", Script = "contoso.json", IsJsonDefined = true, DefinitionPath = saved.FilePath,
            LatestVersion = latest
        };
    }

    /// <summary>A row whose definition is gone, so its stage fails.</summary>
    private PackagerInfo BrokenRow() => new()
    {
        Uid = "broken", Application = "Broken Tool", Script = "broken.json", IsJsonDefined = true,
        DefinitionPath = Path.Combine(_t.NewFolder("gone"), "broken.json"), LatestVersion = "1.0"
    };

    private static PublishPlan PlanFor(params (PackagerInfo Row, string Version)[] rows)
    {
        var systems = new SystemsInUse { ConfigMgr = true, Intune = true, Wsus = true };
        return PublishPlanner.Plan(rows.Select(r => new PublishPlanApp(r.Row.Uid, r.Row.Application, r.Version, false)), systems,
            new PublishReadiness(systems, true, "MCM", @"\\cm01\share", "t", "c", true, "wsus01.contoso.com"));
    }

    private sealed record Staged(Dictionary<string, PackagerExecutionResult> Made, HashSet<string> Stopped,
        List<(string Uid, string Application, PublishRowResult Result)> Results, PackagingRunTally Tally, PublishRunService Runs);

    private static async Task<Staged> StageForRunAsync(PublishPlan plan, params PackagerInfo[] rows)
    {
        var execution = Execution();
        var runs = new PublishRunService(execution, new CountingPublisher());
        var viewModel = PublishRunKit.Create(new SettingsService(), new PublishRunKit.Dialogs(), rows);
        PublishRunKit.Set(viewModel, "_executionService", execution);
        PublishRunKit.Set(viewModel, "_publishRuns", runs);
        PublishRunKit.Set(viewModel, "_stageFailures", new Dictionary<PackagerInfo, string>(ReferenceEqualityComparer.Instance));
        var tally = new PackagingRunTally();
        var results = new List<(string Uid, string Application, PublishRowResult Result)>();
        var task = (Task)typeof(PackagesViewModel).GetMethod("StageForRunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, [rows.ToList(), plan, null, PublishRunTargets.ConfigMgr, tally, results, CancellationToken.None])!;
        await task;
        var staging = task.GetType().GetProperty("Result")!.GetValue(task)!;
        return new Staged((Dictionary<string, PackagerExecutionResult>)staging.GetType().GetProperty("Made")!.GetValue(staging)!,
            (HashSet<string>)staging.GetType().GetProperty("Stopped")!.GetValue(staging)!, results, tally, runs);
    }

    [Fact]
    public async Task AnApplicationWithNoStageIsStagedAndThePublishFindsThatStage()
    {
        var row = await RowAsync("4.5.6");
        var execution = Execution();
        Assert.True(new PublishRunService(execution, new CountingPublisher()).NeedsStage(row, null));
        Assert.Null(execution.ExistingStageManifest(row));

        var staged = await StageForRunAsync(PlanFor((row, "4.5.6")), row);

        Assert.Empty(staged.Stopped);
        Assert.Empty(staged.Results);
        Assert.Equal(0, staged.Made[row.Uid].ExitCode);
        Assert.Equal("Staged", row.Status);
        // The package call of the run reads this manifest.
        Assert.NotNull(Execution().ExistingStageManifest(row));
        Assert.False(staged.Runs.NeedsStage(row, null));
    }

    [Fact]
    public async Task AnApplicationThatIsStagedIsNotStagedAgain()
    {
        var row = await RowAsync("4.5.6");
        Assert.Equal(0, (await Execution().StageAsync(row)).ExitCode);

        var staged = await StageForRunAsync(PlanFor((row, "4.5.6")), row);

        Assert.Empty(staged.Made);
        Assert.Empty(staged.Stopped);
    }

    [Fact]
    public async Task AnApplicationThatDoesNotStageIsPublishedNowhereAndEachSystemSaysWhy()
    {
        var broken = BrokenRow();
        var good = await RowAsync("4.5.6");

        var staged = await StageForRunAsync(PlanFor((broken, "1.0"), (good, "4.5.6")), broken, good);

        Assert.Equal(["broken"], staged.Stopped);
        // The next application still stages.
        Assert.Equal([good.Uid], staged.Made.Keys);
        var result = Assert.Single(staged.Results).Result;
        Assert.Equal(["ConfigMgr", "Intune", "WSUS"], result.Destinations.Select(d => d.Destination));
        Assert.All(result.Destinations, d =>
        {
            Assert.Equal(PublishDestinationKind.Failed, d.Kind);
            Assert.Equal("Failed at stage", d.Text);
            Assert.StartsWith("Not staged, so nothing was published. ", d.Message);
            // The stage threw: the message says the type and a fixed sentence, not the text of the exception (which holds the file name).
            Assert.Contains("Type FileNotFoundException. The step failed.", d.Message);
            Assert.DoesNotContain("broken.json", d.Message);
        });
        Assert.Equal("Stage error", broken.Status);
        Assert.Equal(1, staged.Tally.Failed);
        var advice = PublishRetry.For(result.For("Intune")!)!;
        Assert.False(advice.CanRetry);
        Assert.Equal(PublishRetry.IntuneNotStagedText, advice.Text);
        Assert.True(PublishRetry.For(result.For("ConfigMgr")!)!.CanRetry);
        // The results show the reason.
        var results = new PublishResultsViewModel([("Broken Tool", result)], false, ["ConfigMgr", "Intune", "WSUS"]);
        Assert.Contains(results.Details, line => line.Contains("Type FileNotFoundException. The step failed.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStageOfAnotherVersionThanTheReviewIsNotPublished()
    {
        var row = await RowAsync("4.0");

        var staged = await StageForRunAsync(PlanFor((row, "4.0")), row);

        Assert.Empty(staged.Made);
        Assert.All(Assert.Single(staged.Results).Result.Destinations,
            d => Assert.Contains("Staged 4.5.6, reviewed 4.0;", d.Message));
    }

    [Fact]
    public async Task ASystemThatThePlanSkipsStaysSkippedWhenTheStageFails()
    {
        var broken = BrokenRow();
        var plan = PlanFor((broken, "1.0"));
        plan = plan with
        {
            Rows = [plan.Rows[0] with { Cells = [.. plan.Rows[0].Cells.Select(c => c.Destination == "WSUS"
                ? c with { Kind = PublishCellKind.Skip, Text = "Skip: version already published" } : c)] }]
        };

        var staged = await StageForRunAsync(plan, broken);

        var result = Assert.Single(staged.Results).Result;
        Assert.Equal(PublishDestinationKind.Skipped, result.For("WSUS")!.Kind);
        Assert.Equal(PublishDestinationKind.Failed, result.For("ConfigMgr")!.Kind);
    }

    [Fact]
    public async Task NothingIsStagedForAnApplicationThatThePlanWritesNowhere()
    {
        var row = await RowAsync("4.5.6");
        var plan = PlanFor((row, "4.5.6"));
        plan = plan with { Rows = [plan.Rows[0] with { Cells = [.. plan.Rows[0].Cells.Select(c => c with { Kind = PublishCellKind.Skip })] }] };

        var staged = await StageForRunAsync(plan, row);

        Assert.Empty(staged.Made);
        Assert.Null(Execution().ExistingStageManifest(row));
    }

    [Fact]
    public async Task TheWsusPublishUsesTheStageThatTheRunMade()
    {
        var row = await RowAsync("4.5.6");
        var publisher = new CountingPublisher();
        var runs = new PublishRunService(Execution(), publisher);
        var (stage, failure) = await runs.StageForPublishAsync(row, PublishRunTargets.ConfigMgr, "4.5.6", null, _ => { }, CancellationToken.None);
        Assert.Null(failure);
        var log = new List<string>();

        var run = await runs.PublishWsusRowAsync(row, null, "4.5.6", log.Add, CancellationToken.None, stage);

        Assert.Same(stage, run.Stage);
        Assert.Equal(["4.5.6"], publisher.Versions);
        Assert.DoesNotContain(log, line => line.Contains("Staged to:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStageThatHoldsThePayloadOfAnArchitectureSplitThatIsOffIsMadeAgain()
    {
        var row = await RowAsync("4.5.6");
        var execution = Execution();
        Assert.Equal(0, (await execution.StageAsync(row)).ExitCode);
        var runs = new PublishRunService(execution, new CountingPublisher());
        Assert.False(runs.NeedsStage(row, null));

        var path = execution.ExistingStageManifest(row)!;
        var manifest = new ManifestService().Read(path);
        manifest.OptionalArchitecturePayloadsStaged = true;
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(manifest));

        Assert.True(runs.NeedsStage(row, null));
    }

    [Fact]
    public async Task ARowWithNoVersionGetsItBeforeTheReview()
    {
        var row = await RowAsync("");
        var viewModel = PublishRunKit.Create(new SettingsService(), new PublishRunKit.Dialogs(), row);
        PublishRunKit.Set(viewModel, "_executionService", Execution());

        var read = await (Task<bool>)typeof(PackagesViewModel).GetMethod("ReadMissingVersionsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewModel, [new List<PackagerInfo> { row }])!;

        Assert.True(read);
        Assert.Equal("4.5.6", row.LatestVersion);
    }

    [Fact]
    public void APs1PackagerIsStagedAndABuildThatIsStagedIsNot()
    {
        var runs = new PublishRunService(Execution(), new CountingPublisher());
        var script = new PackagerInfo { Uid = "s", Application = "Script Tool", Script = "package-tool.ps1", FullPath = @"C:\x\package-tool.ps1" };
        var dropped = new PackagerInfo { Uid = "d", Application = "Dropped", StagedManifestPath = @"C:\x\stage-manifest.json" };

        Assert.True(runs.NeedsStage(script, null));
        Assert.False(runs.NeedsStage(dropped, null));
        Assert.False(runs.NeedsStage(script, new RunSnapshot()));
    }
}
