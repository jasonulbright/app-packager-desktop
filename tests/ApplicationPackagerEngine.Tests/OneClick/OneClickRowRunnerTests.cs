using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Models.Inventory;
using ApplicationPackagerEngine.Models.Workbench;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.OneClick;
using ApplicationPackagerEngine.Services.Workbench;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;

namespace ApplicationPackagerEngine.Tests.OneClick;

/// <summary>
/// The per-row One Click run through an execution seam: one snapshot for Stage and every
/// publish, a per-row refusal for a snapshot that cannot be created, history only for a
/// real publish, refusal memory only for a real refusal, a finished publish kept on
/// cancel, the plan's not-ready destinations skipped, and a row restaged only for a stale
/// build left unpublished. Each test has its own data root.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class OneClickRowRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-oneclick-row-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _saved = [];
    private readonly List<string> _log = [];

    public OneClickRowRunnerTests()
    {
        foreach (var name in new[] { AppDataPaths.DataRootVariable, SettingsService.LauncherSiteCodeVariable, SettingsService.LauncherProviderVariable })
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, Path.Combine(_root, "appdata"));
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherProviderVariable, null);
        Directory.CreateDirectory(Path.Combine(_root, "workbench"));
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private sealed class FakeExecution(string root) : IOneClickExecution
    {
        public string Latest { get; set; } = "2.0";
        public RunSnapshot? Snapshot { get; set; } = new() { ApplicationId = "catalog:widget", ProfileId = "default", BuildId = "20261003-120000-abcdef01" };
        public string? SnapshotRefusal { get; set; }
        public bool NoBuildPlan { get; set; }
        public string? SnapshotTarget { get; private set; }
        public int StageExit { get; set; }
        public Func<string, PackagerExecutionResult> Package { get; set; } = target => new PackagerExecutionResult
        {
            StdOut = target == PublishRunTargets.ConfigMgr ? "Packaged: Widget 2.0" : "Staged content ready",
            IntunePublishNote = target == PublishRunTargets.IntuneOnly ? "published (app id intune-1)" : ""
        };
        public WsusStepResult Wsus { get; set; } = new(WsusStepStatus.Published, "published", [], [], "wsus-1");
        public Action<string>? OnPublish { get; set; }
        public List<(string Step, RunSnapshot? Snapshot, string Target)> Calls { get; } = [];
        public List<OnExistingBehavior> OnExisting { get; } = [];

        public Task<string?> GetLatestVersionAsync(PackagerInfo row, CancellationToken ct) => Task.FromResult<string?>(Latest);

        public string VersionSource(PackagerInfo row) => "test-feed";

        /// <summary>The version of the local installer that the stage takes; null for a stage that downloads.</summary>
        public string? LocalVersion { get; set; }

        public string? LocalStageVersion(PackagerInfo row) => LocalVersion;

        public PackagerExecutionService.OneClickBuildPlan? ResolveBuildPlan(PackagerInfo row) => NoBuildPlan ? null : new(root, "catalog:widget", "default", 0);

        /// <summary>The version in the manifest of the stage; null for a stage that exposes no manifest.</summary>
        public string? StagedVersion { get; set; }

        public string? StagedManifestPath(PackagerInfo row, PackagerExecutionResult stage, RunSnapshot? snapshot)
        {
            if (StagedVersion is null) return null;
            var folder = Directory.CreateDirectory(Path.Combine(root, "stage", StagedVersion)).FullName;
            var path = Path.Combine(folder, "stage-manifest.json");
            new ManifestService().Write(path, new StageManifest { AppName = "Widget", SoftwareVersion = StagedVersion });
            return path;
        }

        public RunSnapshot? CreateRowSnapshot(PackagerInfo row, PackagerExecutionService.OneClickBuildPlan plan, string target, out string? refusal)
        {
            SnapshotTarget = target;
            refusal = SnapshotRefusal;
            return SnapshotRefusal is null ? Snapshot : null;
        }

        public Task<PackagerExecutionResult> StageAsync(PackagerInfo row, Action<string> log, RunSnapshot snapshot, CancellationToken ct)
        {
            Calls.Add(("Stage", snapshot, ""));
            return Task.FromResult(new PackagerExecutionResult { ExitCode = StageExit, StdErr = StageExit == 0 ? "" : "stage broke" });
        }

        public Task<PackagerExecutionResult> PackageAsync(PackagerInfo row, string comment, Action<string> log, OnExistingBehavior onExisting,
            RunSnapshot snapshot, string target, CancellationToken ct, string? intuneShareContentPath = null)
        {
            Calls.Add(("Package", snapshot, target));
            OnExisting.Add(onExisting);
            OnPublish?.Invoke(target);
            return Task.FromResult(Package(target));
        }

        public Task<WsusStepResult> PublishWsusAsync(PackagerInfo row, PackagerExecutionResult stage, RunSnapshot snapshot, Action<string> log, CancellationToken ct)
        {
            Calls.Add(("WSUS", snapshot, PublishRunTargets.WsusOnly));
            OnPublish?.Invoke(PublishRunTargets.WsusOnly);
            return Task.FromResult(Wsus);
        }
    }

    private OneClickRowRunner Runner(FakeExecution execution)
    {
        var inventory = new ApplicationInventoryService();
        return new OneClickRowRunner(execution, new SettingsService(), inventory, new ApplicationInventoryProjection(inventory), _log.Add);
    }

    private static OneClickPlanItem Item(bool configMgr, bool wsus, bool intune, IReadOnlyDictionary<string, string>? notReady = null, string? priorKnownVersion = null,
        string planned = "2.0") => new()
    {
        // The version that the plan window showed.
        Version = planned,
        PriorKnownVersion = priorKnownVersion,
        Key = "widget",
        Application = "Widget",
        Row = new PackagerInfo { Uid = "widget", Application = "Widget", Script = "widget.json" },
        ConfigMgr = configMgr,
        Wsus = wsus,
        Intune = intune,
        Include = true,
        NotReady = notReady ?? new Dictionary<string, string>()
    };

    private static OneClickRunOptions Publish => new(OneClickActionNames.StageAndPackage, false, OneClickOnExisting.Skip, "");

    private static AppCheckState Stored()
    {
        var inventory = new ApplicationInventoryService();
        var settings = new SettingsService().Load();
        var state = new AppCheckState();
        if (inventory.GetVendorState("widget") is { } vendor)
        {
            state.LatestVersion = vendor.LatestVersion ?? "";
            state.LastChecked = vendor.LastSucceededAt?.LocalDateTime;
        }
        foreach (var (destination, environment) in ApplicationInventoryProjection.Environments(settings))
        {
            var published = inventory.GetDestinationState("widget", environment, "Publish");
            if (!string.IsNullOrWhiteSpace(published?.LastSuccessVersion))
                state.Published[destination] = new OneClickPublishRecord
                {
                    Version = published.LastSuccessVersion,
                    Id = published.LastSuccessObjectId ?? "",
                    At = OneClickHistory.Stamp(published.LastSuccessAt ?? DateTimeOffset.MinValue)
                };
            if (inventory.GetLatestRefusal("widget", environment, "Publish") is { } refusal)
                state.NotSupported[destination] = new OneClickRefusalRecord
                {
                    Version = refusal.Version,
                    Reason = refusal.Detail ?? "",
                    At = OneClickHistory.Stamp(refusal.At ?? DateTimeOffset.MinValue)
                };
        }
        return state;
    }

    [Fact]
    public async Task OneSnapshotReachesTheStageAndEveryDestination()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(true, true, true);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage", "Package", "WSUS", "Package"], execution.Calls.Select(c => c.Step));
        Assert.All(execution.Calls, c => Assert.Same(execution.Snapshot, c.Snapshot));
        Assert.Equal([PublishRunTargets.ConfigMgr, PublishRunTargets.WsusOnly, PublishRunTargets.IntuneOnly], execution.Calls.Skip(1).Select(c => c.Target));
        Assert.Equal(OneClickOutcomes.Published, item.Outcome);
        Assert.Equal(["ConfigMgr", "Intune", "WSUS"], Stored().Published.Keys.Order());
    }

    [Fact]
    public async Task AConfigMgrPublishRecordsTheCiIdAndTheModelNameOfTheApplication()
    {
        const string model = "ScopeId_X/Application_Widget";
        var execution = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            Package = target => new PackagerExecutionResult { StdOut = "Packaged: Widget 2.0", ConfigMgrCiId = "16780662", ConfigMgrModelName = model }
        };

        await Runner(execution).RunAsync(Item(true, false, false), Publish, CancellationToken.None);

        var settings = new SettingsService().Load();
        var environment = ApplicationInventoryProjection.Environments(settings).Single(e => e.Destination == "ConfigMgr").Environment;
        var state = new ApplicationInventoryService().GetDestinationState("widget", environment, "Publish")!;
        Assert.Equal(("Widget 2.0", "16780662", model), (state.LastSuccessObjectId, state.ConfigMgrCiId, state.ConfigMgrModelName));
    }

    [Fact]
    public async Task ARowForWsusAndIntunePublishesToBoth()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(false, true, true);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage", "WSUS", "Package"], execution.Calls.Select(c => c.Step));
        Assert.Equal(PublishRunTargets.IntuneOnly, execution.Calls[2].Target);
        Assert.Equal(RunTargets.IntuneAndWsus, execution.SnapshotTarget);
        Assert.Equal("published intune-1", item.ResultIntune);
    }

    [Fact]
    public async Task CombinedOneClickCopiesIntuneArtifactBesideTheConfigMgrContent()
    {
        var contentPath = Path.Combine(_root, "share", "Applications", "Contoso", "Widget", "2.0");
        var artifact = Path.Combine(_root, "Widget-2.0.intunewin");
        Directory.CreateDirectory(Path.GetDirectoryName(artifact)!);
        File.WriteAllText(artifact, "encrypted package");
        var execution = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            Package = target => target == PublishRunTargets.ConfigMgr
                ? new PackagerExecutionResult
                {
                    ExitCode = 0, StdOut = "Packaged: Widget 2.0", ConfigMgrOutcome = InventoryOutcome.Succeeded,
                    ConfigMgrContentPath = contentPath
                }
                : new PackagerExecutionResult
                {
                    ExitCode = 0, IntunePublishNote = "published (app id intune-1)",
                    IntuneArtifactPath = artifact, IntuneArtifactShareFileName = "Widget-2.0.intunewin"
                }
        };

        await Runner(execution).RunAsync(Item(true, false, true), Publish, CancellationToken.None);

        var shared = Path.Combine(Path.GetDirectoryName(contentPath)!, "Widget-2.0.intunewin");
        Assert.Equal("encrypted package", File.ReadAllText(shared));
        Assert.Equal("intune-1", Stored().Published["Intune"].Id);
    }

    [Fact]
    public async Task AFailedCombinedShareCopyRetriesWithoutRestagingOrRepublishing()
    {
        var settingsService = new SettingsService();
        var settings = settingsService.Load();
        settings.FileShareRoot = Path.Combine(_root, "share");
        settings.Intune.TenantId = "tenant-1";
        settingsService.Save(settings);
        var environments = ApplicationInventoryProjection.Environments(settings);
        var configMgrEnvironment = environments.Single(item => item.Destination == "ConfigMgr").Environment;
        var intuneEnvironment = environments.Single(item => item.Destination == "Intune").Environment;
        var workbench = Path.Combine(_root, "workbench");
        var execution = new FakeExecution(workbench);
        var identity = new InventoryApplicationIdentity("widget", "catalog:widget", "default", 0);
        var now = DateTimeOffset.UtcNow;
        var source = Path.Combine(_root, "Widget-2.0.intunewin");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllText(source, "encrypted package");
        var destination = Path.Combine(settings.FileShareRoot, "Applications", "Contoso", "Widget", "Widget-2.0.intunewin");
        var inventory = new ApplicationInventoryService();
        inventory.RecordStagedBuild(new InventoryStagedBuild(identity, "2.0", "build-1", "build-record", "stage-manifest", now));
        inventory.RecordDestinationOutcome(new InventoryDestinationOutcome("widget", identity, configMgrEnvironment, "Publish", "2.0",
            InventoryOutcome.Succeeded, "Widget 2.0", now));
        inventory.RecordDestinationOutcome(new InventoryDestinationOutcome("widget", identity, intuneEnvironment, "Publish", "2.0",
            InventoryOutcome.Succeeded, "intune-1", now));
        inventory.RecordDestinationOutcome(new InventoryDestinationOutcome("widget", identity, configMgrEnvironment, "IntuneArtifactCopy:default", "2.0",
            InventoryOutcome.Failed, source, now, BuildId: "build-1",
            Detail: System.Text.Json.JsonSerializer.Serialize(new
            {
                DestinationPath = destination,
                BuildId = "build-1",
                ProfileId = "default",
                ProfileRevision = (int?)0
            })));
        var sealedStage = Directory.CreateDirectory(Path.Combine(workbench, "sealed-current")).FullName;
        BuildRecords.Write(workbench, sealedStage, new StageManifest
        {
            ApplicationId = "catalog:widget", BuildId = "build-1", ProfileId = "default", ProfileRevision = 0, SoftwareVersion = "2.0",
            ScriptSigning = new System.Text.Json.Nodes.JsonObject { ["PolicyDigest"] = settings.ScriptSigning.PolicyDigest }
        });
        Assert.True(BuildRecords.IsCurrent(workbench, "catalog:widget", "default", "2.0", 0, settings.ScriptSigning.PolicyDigest));
        Assert.NotNull(inventory.GetPackageState("catalog:widget", "default"));
        var projection = new ApplicationInventoryProjection(inventory);
        var plan = new PackagerExecutionService.OneClickBuildPlan(workbench, "catalog:widget", "default", 0);
        var entry = projection.Entry(new PackagerInfo { Uid = "widget", Application = "Widget" }, settings, plan, false);
        Assert.NotNull(entry.LastStaged);
        Assert.Equal("2.0", entry.Published[OneClickDestinations.ConfigMgr].Version);
        Assert.Equal("2.0", entry.Published[OneClickDestinations.Intune].Version);
        var runner = new OneClickRowRunner(execution, new SettingsService(), inventory, new ApplicationInventoryProjection(inventory), _log.Add);

        await runner.RunAsync(Item(true, false, true, priorKnownVersion: "2.0"), Publish, CancellationToken.None);

        Assert.True(File.Exists(destination), string.Join(Environment.NewLine, _log));
        Assert.Equal("encrypted package", File.ReadAllText(destination));
        Assert.Empty(execution.Calls);
        Assert.Equal(InventoryOutcome.Succeeded, inventory.GetDestinationState("widget", configMgrEnvironment, "IntuneArtifactCopy:default")!.LastAttemptOutcome);

    }

    [Fact]
    public async Task ForcedStageSupersedesAPendingCombinedShareCopy()
    {
        var settingsService = new SettingsService();
        var settings = settingsService.Load();
        settings.FileShareRoot = Path.Combine(_root, "share");
        settings.Intune.TenantId = "tenant-1";
        settingsService.Save(settings);
        var configMgrEnvironment = ApplicationInventoryProjection.Environments(settings)
            .Single(item => item.Destination == "ConfigMgr").Environment;
        var identity = new InventoryApplicationIdentity("widget", "catalog:widget", "default", 0);
        var now = DateTimeOffset.UtcNow;
        var inventory = new ApplicationInventoryService();
        inventory.RecordStagedBuild(new InventoryStagedBuild(identity, "2.0", "build-1", "build-record", "stage-manifest", now));
        inventory.RecordDestinationOutcome(new InventoryDestinationOutcome("widget", identity, configMgrEnvironment, "IntuneArtifactCopy:default", "2.0",
            InventoryOutcome.Failed, Path.Combine(_root, "missing.intunewin"), now, BuildId: "build-1",
            Detail: System.Text.Json.JsonSerializer.Serialize(new
            {
                DestinationPath = Path.Combine(settings.FileShareRoot, "Applications", "Contoso", "Widget", "Widget-2.0.intunewin"),
                BuildId = "build-1",
                ProfileId = "default",
                ProfileRevision = (int?)0
            })));
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var workbench = Path.Combine(_root, "workbench");
        var sealedStage = Directory.CreateDirectory(Path.Combine(workbench, "sealed-current")).FullName;
        BuildRecords.Write(workbench, sealedStage, new StageManifest
        {
            ApplicationId = "catalog:widget", BuildId = "build-1", ProfileId = "default", ProfileRevision = 0, SoftwareVersion = "2.0",
            ScriptSigning = new System.Text.Json.Nodes.JsonObject { ["PolicyDigest"] = settings.ScriptSigning.PolicyDigest }
        });

        var runner = new OneClickRowRunner(execution, settingsService, inventory, new ApplicationInventoryProjection(inventory), _log.Add);
        await runner.RunAsync(Item(true, false, true, priorKnownVersion: "2.0"), Publish with { Force = true }, CancellationToken.None);

        Assert.Contains(execution.Calls, call => call.Step == "Stage");
    }

    /// <summary>
    /// Every combination of the three destinations publishes to exactly the destinations it names and to no other, with no ConfigMgr
    /// site configured: a call for ConfigMgr, WSUS or Intune happens only for a destination in the set.
    /// </summary>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task EveryCombinationPublishesToExactlyItsDestinations(bool configMgr, bool wsus, bool intune)
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(configMgr, wsus, intune);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsService.SettingsPath)!);
        File.WriteAllText(SettingsService.SettingsPath, """{"SiteCode":"","SiteCodeSaved":true,"FileShareRoot":""}""");
        Assert.True(string.IsNullOrWhiteSpace(new SettingsService().Load().SiteCode));

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        var expected = new List<(string Step, string Target)> { ("Stage", "") };
        if (configMgr) expected.Add(("Package", PublishRunTargets.ConfigMgr));
        if (wsus) expected.Add(("WSUS", PublishRunTargets.WsusOnly));
        if (intune) expected.Add(("Package", PublishRunTargets.IntuneOnly));
        Assert.Equal(expected, execution.Calls.Select(c => (c.Step, c.Target)));
        Assert.Equal(new DestinationSet(configMgr, wsus, intune), DestinationSet.FromTarget(execution.SnapshotTarget));
        Assert.Equal(OneClickOutcomes.Published, item.Outcome);
        var published = new List<string>();
        if (configMgr) published.Add("ConfigMgr");
        if (intune) published.Add("Intune");
        if (wsus) published.Add("WSUS");
        Assert.Equal(published.Order(), Stored().Published.Keys.Order());
    }

    [Fact]
    public async Task ASnapshotThatCannotBeCreatedRefusesTheRowAndNothingStages()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { SnapshotRefusal = "SigningCertificateUnavailable: no certificate" };
        var item = Item(true, false, false);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Empty(execution.Calls);
        Assert.Equal(OneClickOutcomes.Failed, item.Outcome);
        Assert.Equal("run snapshot refused: SigningCertificateUnavailable: no certificate", item.Reason);
    }

    [Fact]
    public async Task AConfigMgrApplicationWhoseContentStepFailedIsRecordedAsPartialWithItsCiId()
    {
        const string model = "ScopeId_X/Application_Widget";
        const string reason = "ConfigMgr application created, but a step after it failed: Content distribution to 'All DPs' failed: denied";
        var execution = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            Package = _ => new PackagerExecutionResult
            {
                ExitCode = 1, StdOut = "Packaged: Widget 2.0", StdErr = reason,
                ConfigMgrOutcome = InventoryOutcome.Partial, ConfigMgrCiId = "16780662", ConfigMgrModelName = model
            }
        };
        var item = Item(true, false, false);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        var settings = new SettingsService().Load();
        var environment = ApplicationInventoryProjection.Environments(settings).Single(e => e.Destination == "ConfigMgr").Environment;
        var state = new ApplicationInventoryService().GetDestinationState("widget", environment, "Publish")!;
        Assert.Equal(InventoryOutcome.Partial, state.LastAttemptOutcome);
        Assert.Equal(("Widget 2.0", "16780662", model), (state.LastSuccessObjectId, state.ConfigMgrCiId, state.ConfigMgrModelName));
        Assert.Contains("Content distribution to 'All DPs' failed: denied", state.LastAttemptDetail);
        Assert.StartsWith("failed", item.ResultConfigMgr);
        Assert.Equal(OneClickOutcomes.Failed, item.Outcome);
    }

    [Fact]
    public async Task AFailedDestinationIsNotRecordedAsPublished()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            Package = _ => new PackagerExecutionResult { ExitCode = 1, StdErr = "site unreachable" }
        };
        var item = Item(true, true, false);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal("failed: exit code 1", item.ResultConfigMgr);
        Assert.Equal(["WSUS"], Stored().Published.Keys);
        Assert.Equal(OneClickOutcomes.Failed, item.Outcome);
    }

    [Fact]
    public async Task ARowThatPublishesToOneDestinationAndFailsAnotherIsRecordedAsPartial()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            Wsus = new(WsusStepStatus.Failed, "server unreachable", [], [])
        };
        var item = Item(true, true, false);
        var inventory = new ApplicationInventoryService();
        var runner = new OneClickRowRunner(execution, new SettingsService(), inventory,
            new ApplicationInventoryProjection(inventory), _log.Add);

        await runner.RunAsync(item, Publish, CancellationToken.None);

        var check = Assert.Single(inventory.GetEvents("widget", 20), record => record.Kind == "VendorCheck");
        var operation = Assert.IsType<InventoryOperationState>(inventory.GetOperation(check.OperationId!));
        Assert.Equal(InventoryOutcome.Partial, operation.Outcome);
        Assert.Equal("published Widget 2.0", item.ResultConfigMgr);
        Assert.StartsWith("failed:", item.ResultWsus);
    }

    [Fact]
    public async Task RefusalMemoryIsWrittenOnlyForARealRefusal()
    {
        var failing = new FakeExecution(Path.Combine(_root, "workbench")) { Wsus = new(WsusStepStatus.Failed, "server unreachable", [], []) };
        await Runner(failing).RunAsync(Item(false, true, false), Publish, CancellationToken.None);
        Assert.Empty(Stored().NotSupported);

        var refusing = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            Latest = "3.0",
            Wsus = new(WsusStepStatus.Refused, "not supported: CustomInstall. text", ["CustomInstall"], [])
        };
        var item = Item(false, true, false, planned: "3.0");
        await Runner(refusing).RunAsync(item, Publish, CancellationToken.None);
        Assert.Equal("3.0", Stored().NotSupported["WSUS"].Version);
        Assert.Equal(OneClickOutcomes.NotSupported, item.Outcome);
    }

    [Fact]
    public async Task ACancelAfterAPublishKeepsItsResultAndHistoryAndTheReasonSaysWhatWasPublished()
    {
        using var cts = new CancellationTokenSource();
        var execution = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            OnPublish = target => { if (target == PublishRunTargets.ConfigMgr) cts.Cancel(); }
        };
        var item = Item(true, true, false);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner(execution).RunAsync(item, Publish, cts.Token));

        Assert.Equal(["Stage", "Package"], execution.Calls.Select(c => c.Step));
        Assert.Equal("published Widget 2.0", item.ResultConfigMgr);
        Assert.Equal("2.0", Stored().Published["ConfigMgr"].Version);
        Assert.Equal(OneClickOutcomes.Published, item.Outcome);
        Assert.Equal("run canceled after publishing to ConfigMgr", item.Reason);
    }

    [Fact]
    public async Task ADestinationThePlanMarkedNotReadyIsSkippedWithThePlansReason()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(true, true, false, new Dictionary<string, string> { ["ConfigMgr"] = "Configuration Manager console not detected" });

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage", "WSUS"], execution.Calls.Select(c => c.Step));
        Assert.Equal("skipped: Configuration Manager console not detected", item.ResultConfigMgr);
        Assert.Contains("ConfigMgr: Configuration Manager console not detected", item.Reason);
        Assert.DoesNotContain("ConfigMgr", Stored().Published.Keys);
    }

    [Fact]
    public async Task ForceDoesNotPublishToANotReadyDestination()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(true, false, false, new Dictionary<string, string> { ["ConfigMgr"] = "site code not set" });

        await Runner(execution).RunAsync(item, Publish with { Force = true }, CancellationToken.None);

        Assert.DoesNotContain(execution.Calls, c => c.Step == "Package");
    }

    /// <summary>The check and the stage of 2.0 from the day before, and optionally its publish to one destination.</summary>
    private static void SeedEarlierRun(string? publishedTo = null)
    {
        var inventory = new ApplicationInventoryService();
        var settings = new SettingsService().Load();
        var identity = new InventoryApplicationIdentity("widget", "catalog:widget", "default", 0);
        var at = DateTimeOffset.UtcNow.AddDays(-1);
        inventory.RecordVendorCheck(new InventoryVendorCheck("widget", "Widget", "2.0", "test-feed", InventoryOutcome.Succeeded, at));
        inventory.RecordStagedBuild(new InventoryStagedBuild(identity, "2.0", "old-build", "build.json", "manifest.json", at));
        if (publishedTo is null) return;
        var environment = ApplicationInventoryProjection.Environments(settings).First(e => e.Destination == publishedTo).Environment;
        inventory.RecordDestinationOutcome(new InventoryDestinationOutcome("widget", identity, environment, "Publish", "2.0",
            InventoryOutcome.Succeeded, "Widget 2.0", at, "old-build"));
    }

    [Fact]
    public async Task ARowRestagedOnlyForAStaleBuildIsNotRepublishedToASiteThatCarriesTheVersionWithoutAPublishRecord()
    {
        SeedEarlierRun();
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(true, false, false);
        item.Row!.CurrentVersion = "2.0";

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage"], execution.Calls.Select(c => c.Step));
        Assert.Equal(OneClickOutcomes.Staged, item.Outcome);
    }

    [Fact]
    public async Task AStaleBuildIsPublishedAgainToADestinationThatHasAPublishRecord()
    {
        // No sealed build of this profile revision and signing policy exists, so the build is stale.
        SeedEarlierRun(publishedTo: "ConfigMgr");
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(true, false, false);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage", "Package"], execution.Calls.Select(c => c.Step));
        Assert.Equal(OneClickOutcomes.Published, item.Outcome);
    }

    [Fact]
    public async Task WithoutForceASiteVersionNewerThanTheVendorVersionIsNotPublishedOver()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "6.5.7" };
        var item = Item(true, false, false);
        item.Row!.CurrentVersion = "99.0";

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage"], execution.Calls.Select(c => c.Step));
        Assert.Equal("skipped: site version 99.0 is newer than 6.5.7", item.ResultConfigMgr);
        Assert.Equal("ConfigMgr: site version 99.0 is newer than 6.5.7", item.Reason);
        Assert.Equal(OneClickOutcomes.Staged, item.Outcome);
        Assert.DoesNotContain("ConfigMgr", Stored().Published.Keys);
    }

    [Fact]
    public async Task ForcePublishesOverASiteVersionNewerThanTheVendorVersion()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "6.5.7" };
        var item = Item(true, false, false, planned: "6.5.7");
        item.Row!.CurrentVersion = "99.0";

        await Runner(execution).RunAsync(item, Publish with { Force = true }, CancellationToken.None);

        Assert.Equal(["Stage", "Package"], execution.Calls.Select(c => c.Step));
    }

    [Fact]
    public async Task AChangedBuildOfAPublishedVersionReplacesTheApplicationUnderTheOverwritePolicy()
    {
        SeedEarlierRun(publishedTo: "ConfigMgr");
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(true, false, false);

        await Runner(execution).RunAsync(item, Publish with { OnExisting = OneClickOnExisting.Overwrite }, CancellationToken.None);

        Assert.Equal(["Stage", "Package"], execution.Calls.Select(c => c.Step));
        Assert.Equal([OnExistingBehavior.Overwrite], execution.OnExisting);
        Assert.Equal("published Widget 2.0", item.ResultConfigMgr);
        Assert.Equal(OneClickOutcomes.Published, item.Outcome);
    }

    [Fact]
    public async Task AChangedBuildOfAPublishedVersionIsSkippedUnderTheSkipPolicyAndTheRecordStays()
    {
        SeedEarlierRun(publishedTo: "ConfigMgr");
        var execution = new FakeExecution(Path.Combine(_root, "workbench"))
        {
            Package = _ => new PackagerExecutionResult
            {
                StdOut = "Packaged: Widget 2.0", Conflict = new ExistingApplicationConflict("Widget 2.0", "2.0", "2.0")
            }
        };
        var item = Item(true, false, false);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage", "Package"], execution.Calls.Select(c => c.Step));
        Assert.Equal([OnExistingBehavior.Skip], execution.OnExisting);
        Assert.Equal("skipped: application Widget 2.0 already exists", item.ResultConfigMgr);
        Assert.Equal("ConfigMgr: application exists, policy Skip", item.Reason);
        Assert.Equal(OneClickOutcomes.Skipped, item.Outcome);
        Assert.Equal("2.0", Stored().Published["ConfigMgr"].Version);
    }

    private static OneClickPlanItem ItemWithCveCells(out PackagerInfo row)
    {
        row = new PackagerInfo
        {
            Uid = "widget", Application = "Widget", Script = "widget.json", Cpe = "cpe:2.3:a:v:widget:*:*:*:*:*:*:*:*",
            CurrentVersion = "1.0", LatestVersion = "1.5"
        };
        CveRowState.Preload(row, new ApplicationPackagerEngine.Services.Vulnerability.VulnerabilitySummary
        {
            QueriedAt = "2026-10-11T12:00:00Z", From = "1.0", To = "1.5", Source = "NVD", Count = 3, KevCount = 1,
            FixedInLatestCount = 1, FixedEarlierCount = 2, FixedUnknownCount = 0
        });
        Assert.Equal("3", row.CveCount);
        return new OneClickPlanItem
        {
            Key = "widget", Application = "Widget", Row = row, ConfigMgr = true, Include = true, NotReady = new Dictionary<string, string>()
        };
    }

    private static OneClickRunOptions Report => new(OneClickActionNames.Report, false, OneClickOnExisting.Skip, "");

    [Fact]
    public async Task ANewVendorVersionClearsTheCveCellsThatDescribedTheOldOne()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "2.0" };
        var item = ItemWithCveCells(out var row);

        await Runner(execution).RunAsync(item, Report, CancellationToken.None);

        Assert.Equal("2.0", row.LatestVersion);
        Assert.Equal(("", "", ""), (row.CveCount, row.CveKev, row.CveFixed));
        Assert.Equal("Update available", row.Status);
    }

    [Fact]
    public async Task TheVersionKnownBeforeTheChainChecksDecidesWhetherAnUpdateIsAvailable()
    {
        // The chain checks of One Click already recorded 2.0; the plan carries the version that the history held before them.
        SeedEarlierRun();
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "2.0" };
        var withPrior = Item(true, false, false, priorKnownVersion: "1.0");
        await Runner(execution).RunAsync(withPrior, Report, CancellationToken.None);
        Assert.Equal("Update available", withPrior.Row!.Status);

        var withoutPrior = Item(true, false, false);
        await Runner(execution).RunAsync(withoutPrior, Report, CancellationToken.None);
        Assert.Equal("Up to date", withoutPrior.Row!.Status);
    }

    [Fact]
    public async Task AnUnchangedVendorVersionKeepsTheCveCellsAndTheCountOnTheStatus()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "1.5" };
        var item = ItemWithCveCells(out var row);

        await Runner(execution).RunAsync(item, Report, CancellationToken.None);

        Assert.Equal("3", row.CveCount);
        Assert.Equal("Update available (3 CVEs, 1 in KEV)", row.Status);
    }

    [Fact]
    public async Task AVendorVersionOlderThanTheOneLastSeenIsSkippedAndTheNewerVersionStaysOnRecord()
    {
        SeedEarlierRun();
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "1.9" };
        var item = Item(true, true, false);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Empty(execution.Calls);
        Assert.Equal(OneClickOutcomes.Skipped, item.Outcome);
        Assert.Equal("vendor reports 1.9, older than 2.0 seen before", item.Reason);
        Assert.Equal("Vendor older than last seen", item.Row!.Status);
        Assert.Equal("2.0", Stored().LatestVersion);
    }

    [Fact]
    public async Task ForceActsOnAVendorVersionOlderThanTheOneLastSeen()
    {
        SeedEarlierRun();
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "1.9" };
        var item = Item(true, false, false, planned: "1.9");

        await Runner(execution).RunAsync(item, Publish with { Force = true }, CancellationToken.None);

        Assert.Equal(["Stage", "Package"], execution.Calls.Select(c => c.Step));
        Assert.Equal("1.9", Stored().LatestVersion);
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("")]
    public async Task ARunPublishesNothingWhenTheCheckReadsAnotherVersionThanThePlanShowed(string planned)
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench"));
        var item = Item(true, true, true, planned: planned);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Empty(execution.Calls);
        Assert.Equal(OneClickOutcomes.Skipped, item.Outcome);
        Assert.Equal($"the plan showed {(planned.Length > 0 ? planned : "no version")} and the check now reads 2.0; open One Click again and review the plan", item.Reason);
    }

    [Theory]
    [InlineData("1.9")]
    [InlineData("2.0.0.0")]
    public async Task ALocalInstallerRowPublishesTheVersionOfItsFileWhileTheVendorVersionDecidesTheUpdate(string file)
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "2.0", LocalVersion = file, StagedVersion = file };
        var item = Item(true, false, false, planned: file);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage", "Package"], execution.Calls.Select(c => c.Step));
        Assert.Equal(OneClickOutcomes.Published, item.Outcome);
        Assert.Equal(file, item.Version);
        Assert.Equal("2.0", item.Row!.LatestVersion);
        Assert.Equal("2.0", Stored().LatestVersion);
    }

    [Fact]
    public async Task ALocalVersionOlderThanTheSiteIsNotPublishedOverIt()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "24.0", LocalVersion = "23.0", StagedVersion = "23.0" };
        var item = Item(true, false, false, planned: "23.0");
        item.Row!.CurrentVersion = "24.0";

        await Runner(execution).RunAsync(item, Publish with { OnExisting = OneClickOnExisting.Overwrite }, CancellationToken.None);

        Assert.Equal(["Stage"], execution.Calls.Select(c => c.Step));
        Assert.Equal("skipped: site version 24.0 is newer than 23.0", item.ResultConfigMgr);
        Assert.DoesNotContain("ConfigMgr", Stored().Published.Keys);
    }

    [Fact]
    public async Task APublishOfALocalVersionIsRecordedAsThatVersionAndIsNotPublishedAgain()
    {
        var workbench = Path.Combine(_root, "workbench");
        var execution = new FakeExecution(workbench) { Latest = "2.0", LocalVersion = "1.9", StagedVersion = "1.9" };
        await Runner(execution).RunAsync(Item(true, false, false, planned: "1.9"), Publish, CancellationToken.None);
        Assert.Equal("1.9", Stored().Published["ConfigMgr"].Version);

        // The sealed build of 1.9 with the current profile and signing policy: the build is not stale.
        var stage = Directory.CreateDirectory(Path.Combine(workbench, "sealed")).FullName;
        BuildRecords.Write(workbench, stage, new StageManifest
        {
            ApplicationId = "catalog:widget", BuildId = "20261003-120000-aaaaaaaa", ProfileId = "default", ProfileRevision = 0, SoftwareVersion = "1.9",
            ScriptSigning = new System.Text.Json.Nodes.JsonObject { ["PolicyDigest"] = new SettingsService().Load().ScriptSigning.PolicyDigest }
        });
        var again = new FakeExecution(workbench) { Latest = "2.0", LocalVersion = "1.9", StagedVersion = "1.9" };
        var item = Item(true, false, false, planned: "1.9");

        await Runner(again).RunAsync(item, Publish, CancellationToken.None);

        Assert.DoesNotContain("Package", again.Calls.Select(c => c.Step));
        Assert.Equal("already published 1.9", item.ResultConfigMgr);
    }

    [Theory]
    [InlineData("", "ConfigMgr: site version 24.0 is newer than 23.0")]
    [InlineData("23.0", "WSUS: 23.0 already published")]
    public void ThePlanSkipsByTheVersionOfTheLocalInstaller(string published, string reason)
    {
        var configMgr = published.Length == 0;
        var settings = new OneClickPlanSettings
        {
            Tracked = ["widget"],
            DefaultDestinations = new DestinationSet(configMgr, !configMgr, false),
            Readiness = new Dictionary<string, OneClickReadiness> { ["ConfigMgr"] = OneClickReadiness.Yes, ["WSUS"] = OneClickReadiness.Yes }
        };
        var history = new Dictionary<string, OneClickHistoryEntry>();
        if (!configMgr)
            history["widget"] = new() { Published = new Dictionary<string, OneClickPublishRecord> { ["WSUS"] = new() { Version = published } } };

        var row = Assert.Single(OneClickPlanner.Plan(
            [new OneClickApp("widget", "Widget", "Contoso", "24.0", configMgr ? "24.0" : "") { StageVersion = "23.0" }],
            settings, history, OneClickActionNames.StageAndPackage, false, DateTime.Now));

        Assert.Empty(row.PublishTo);
        Assert.Equal(reason, row.Reason);
    }

    [Fact]
    public async Task ALocalInstallerThatChangedAfterThePlanIsNotPublished()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { Latest = "2.0", LocalVersion = "2.0.0.1" };
        var item = Item(true, false, false, planned: "1.9");

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Empty(execution.Calls);
        Assert.Equal("the plan showed 1.9 and the installer source folder now holds 2.0.0.1; open One Click again and review the plan", item.Reason);
    }

    [Fact]
    public async Task ARunPublishesNothingWhenTheStageHoldsANewerVersion()
    {
        var execution = new FakeExecution(Path.Combine(_root, "workbench")) { StagedVersion = "2.1" };
        var item = Item(true, true, true);

        await Runner(execution).RunAsync(item, Publish, CancellationToken.None);

        Assert.Equal(["Stage"], execution.Calls.Select(c => c.Step));
        Assert.Equal(OneClickOutcomes.Failed, item.Outcome);
        Assert.Equal("Staged 2.1, reviewed 2.0; check the version and review again. Nothing was published.", item.Reason);
        Assert.DoesNotContain("ConfigMgr", Stored().Published.Keys);
    }

    [Fact]
    public void ThePlanCarriesTheNotReadyDestinationsOfARowThatWaitsForTheCheck()
    {
        var settings = new OneClickPlanSettings
        {
            Tracked = ["widget"],
            DefaultDestinations = new DestinationSet(true, true, false),
            Readiness = new Dictionary<string, OneClickReadiness>
            {
                ["ConfigMgr"] = new(false, "Configuration Manager console not detected"),
                ["WSUS"] = OneClickReadiness.Yes
            }
        };

        var row = Assert.Single(OneClickPlanner.Plan([new OneClickApp("widget", "Widget", "Contoso")], settings,
            new Dictionary<string, OneClickHistoryEntry>(), OneClickActionNames.StageAndPackage, false, DateTime.Now));

        Assert.Equal("Configuration Manager console not detected", row.NotReady["ConfigMgr"]);
        Assert.Equal(["WSUS"], row.PublishTo);
    }
}
