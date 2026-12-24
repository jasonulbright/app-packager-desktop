using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Inventory;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.OneClick;
using ApplicationPackagerEngine.Services.Workbench;
using ApplicationPackagerEngine.Services.Wsus;
using ApplicationPackagerEngine.Tests.AddFromInstaller;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests.RealFlows;

/// <summary>
/// Flow F15: One Click stages one application. The door is the real OneClickRowRunner over the real
/// OneClickExecution and the real PackagerExecutionService. The input is a definition that Add from file
/// saved for a real MSI. The row is planned for Stage with no destination. The effects are the stage folder
/// with stage-manifest.json, the history in the application inventory, the row outcome and the report files.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class OneClickRealStageTests : IDisposable
{
    private const string MsiVersion = "4.5.6";

    private readonly WorkbenchTestRoot _t = new();
    private readonly AddFromInstallerTestBed _bed = new();
    private readonly Dictionary<string, string?> _saved = [];
    private readonly string _downloadRoot;
    private readonly List<string> _log = [];

    public OneClickRealStageTests()
    {
        foreach (var name in new[] { AppDataPaths.DataRootVariable, WorkbenchPaths.DataRootVariable, SettingsService.LauncherSiteCodeVariable, SettingsService.LauncherProviderVariable })
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _t.NewFolder("appdata"));
        Environment.SetEnvironmentVariable(WorkbenchPaths.DataRootVariable, _t.Store.DataRoot);
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherProviderVariable, null);
        _downloadRoot = _t.NewFolder("downloads");
        var settings = new SettingsService();
        var s = settings.Load();
        s.DownloadRoot = _downloadRoot;
        settings.SaveOperatorEdit(s);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        _bed.Dispose();
        _t.Dispose();
    }

    private static PackagerExecutionService Service()
    {
        var settings = new SettingsService();
        return new PackagerExecutionService(settings, ProfileStageFixture.Service(),
            new IntuneDeploymentService(settings), new DeploymentConditionsService(settings));
    }

    private async Task<PackagerInfo> SavedRowAsync()
    {
        var service = _bed.Real();
        var report = await service.AnalyzeAsync(_bed.Msi(), new Progress<string>(), CancellationToken.None);
        var saved = await service.SaveAsync(report, new Services.AddFromInstaller.AddSaveOptions(DefinitionsFolder: _bed.Definitions), CancellationToken.None);
        return new PackagerInfo { Uid = saved.DefinitionId, Application = "Contoso Tool", IsJsonDefined = true, DefinitionPath = saved.FilePath };
    }

    [Fact]
    public async Task AStageOnlyRowStagesTheMsiAndLeavesTheManifestTheHistoryTheOutcomeAndTheReport()
    {
        var row = await SavedRowAsync();
        var inventory = new ApplicationInventoryService();
        var runner = new OneClickRowRunner(new OneClickExecution(Service(), new WsusPublishService()), new SettingsService(),
            inventory, new ApplicationInventoryProjection(inventory), _log.Add);
        var item = new OneClickPlanItem
        {
            Key = row.Uid,
            Application = row.Application,
            Row = row,
            Version = MsiVersion,
            Include = true
        };
        var started = DateTime.Now;

        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await runner.RunAsync(item, new OneClickRunOptions(OneClickActionNames.Stage, false, OneClickOnExisting.Skip, ""), limit.Token);

        // The row outcome.
        Assert.True(item.Outcome == OneClickOutcomes.Staged, $"Outcome {item.Outcome}: {item.Reason}. Log: {string.Join(" | ", _log)}");

        // The stage folder: a manifest that carries the version of the MSI.
        var manifestPath = Assert.Single(Directory.GetFiles(_downloadRoot, "stage-manifest.json", SearchOption.AllDirectories));
        var manifest = new ManifestService().Read(manifestPath);
        Assert.Equal(MsiVersion, manifest.SoftwareVersion);
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(manifestPath)!, manifest.InstallerFile)));

        // The history: the inventory names the staged version, the build and the manifest.
        var plan = Service().ResolveBuildPlan(row);
        Assert.NotNull(plan);
        var package = inventory.GetPackageState(plan!.ApplicationId, plan.ProfileId);
        Assert.NotNull(package);
        Assert.Equal(MsiVersion, package!.Version);
        Assert.Equal(manifest.BuildId, package.BuildId);
        Assert.Equal(Path.GetFullPath(manifestPath), Path.GetFullPath(package.ManifestPath));
        Assert.True(File.Exists(package.BuildRecordPath), package.BuildRecordPath);
        var operation = Assert.Single(inventory.GetOperations(row.Uid), o => o.Kind == "OneClickRow");
        Assert.Equal(InventoryOutcome.Succeeded, operation.Outcome);

        // The report: one Markdown file and one JSON file that list the application, the version and the outcome.
        var reportRow = new OneClickReportRow
        {
            Key = item.Key,
            Application = item.Application,
            Version = item.Version,
            Outcome = item.Outcome,
            Reason = item.Reason,
            Results = item.Results,
            Ids = new Dictionary<string, string>(item.Ids),
            Details = new Dictionary<string, string>(item.Details)
        };
        var run = new OneClickReportRun
        {
            Started = started,
            Ended = DateTime.Now,
            Operator = @"CONTOSO\packager",
            Computer = "PKG01",
            Action = OneClickActionNames.Label(OneClickActionNames.Stage)
        };
        var (markdownPath, jsonPath) = OneClickReportWriter.Write(run, [reportRow], Path.Combine(_t.Root, "reports"));

        var markdownLine = Assert.Single(File.ReadAllLines(markdownPath), l => l.Contains("Contoso Tool", StringComparison.Ordinal));
        Assert.Contains(MsiVersion, markdownLine);
        Assert.Contains(OneClickOutcomes.Staged, markdownLine);
        var json = JsonNode.Parse(File.ReadAllText(jsonPath))!.AsObject();
        var application = Assert.Single(json["Applications"]!.AsArray())!.AsObject();
        Assert.Equal("Contoso Tool", (string?)application["Application"]);
        Assert.Equal(MsiVersion, (string?)application["Version"]);
        Assert.Equal(OneClickOutcomes.Staged, (string?)application["Outcome"]);
    }
}
