using System.Text.Json;
using System.Windows.Threading;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.AddFromInstaller;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests.AddFlow;

[Collection(ProcessEnvironmentCollection.Name)]
[Trait("Tier", "Full")]
public sealed class AddFromWebViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-add-web-" + Guid.NewGuid().ToString("N"));
    private readonly string? _savedRoot = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);

    public AddFromWebViewModelTests()
    {
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _savedRoot);
        TestCleanup.DeleteDirectory(_root);
    }

    private sealed class Harness
    {
        public FakeAddService Service { get; } = new();
        public FakeResultActions Actions { get; } = new();
        public FakeSnackbar Snackbar { get; } = new();
        public AddAppViewModel ViewModel { get; }
        public string DefinitionsRoot { get; }

        public Harness(string root, string? downloadRoot)
        {
            DefinitionsRoot = Path.Combine(root, "definitions");
            var settings = new SettingsService();
            settings.ApplyRunOverrides(s => s.DownloadRoot = downloadRoot ?? "");
            ViewModel = new AddAppViewModel(settingsService: settings, snackbarService: Snackbar, service: Service, results: new AddResultViewModel(Actions))
            {
                DefinitionsRoot = DefinitionsRoot,
                Scrape = (_, _) => Task.FromResult<(string?, string?)>(("1.2.3.0", "1.2.3"))
            };
            ViewModel.Vendor = "Contoso";
            ViewModel.ApplicationName = "Contoso App";
            ViewModel.ScraperUrl = "https://example.com/releases";
            ViewModel.ScraperPattern = @"(\d+\.\d+\.\d+)";
            ViewModel.DownloadUrl = "https://example.com/contoso-{display_version}.msi";
        }

        public void Scrape()
        {
            var run = ViewModel.TestScrapeCommand.ExecuteAsync(null);
            StaTestHelper.PumpUntil(() => run.IsCompleted, StaTestHelper.FakeStateWait);
        }

        public void GoTo(int step)
        {
            while (ViewModel.CurrentStep < step) ViewModel.NextStepCommand.Execute(null);
        }

        public void Analyze(AddAnalysisResult result, int index = 0)
        {
            ViewModel.AnalyzeCommand.Execute(null);
            Service.WaitForAnalysis(index).Result.SetResult(result);
            StaTestHelper.PumpUntil(() => ViewModel.HasAnalysis && !ViewModel.IsBusy, StaTestHelper.FakeStateWait);
        }
    }

    private void OnSta(Action<Harness> test, bool withDownloadRoot = true) => StaTestHelper.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        test(new Harness(_root, withDownloadRoot ? Path.Combine(_root, "downloads") : null));
    });

    [Fact]
    public void TheWizardHasTheAnalysisAndDetectionSteps() => OnSta(h =>
    {
        var titles = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            titles.Add(h.ViewModel.StepTitle);
            h.ViewModel.NextStepCommand.Execute(null);
        }
        Assert.Equal(["Step 1 of 7: Basic Information", "Step 2 of 7: Version Source", "Step 3 of 7: Download Configuration",
            "Step 4 of 7: Installer Analysis", "Step 5 of 7: Install and Uninstall", "Step 6 of 7: Detection", "Step 7 of 7: Review and Save"], titles);
        Assert.True(h.ViewModel.CanSave);
        Assert.Equal(["HttpRegex", "JsonQuery", "FileVersion"], h.ViewModel.ScraperTypeOptions);
    });

    [Fact]
    public void TheAnalysisFetchesTheInstallerOnceAndAnalyzesIt() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.InstallerFileName = "contoso-{version}.msi";
        h.Analyze(FakeAddService.Result(path: Path.Combine(_root, "downloads", "setup.msi")));

        var request = Assert.Single(h.Service.Fetches);
        Assert.Equal("https://example.com/contoso-1.2.3.msi", request.Url);
        Assert.Equal("contoso-1.2.3.0.msi", request.FileName);
        Assert.Equal(Path.Combine(_root, "downloads"), request.DownloadRoot);
        Assert.Equal(Path.Combine(_root, "downloads", "setup.msi"), Assert.Single(h.Service.Analyses).Path);
        Assert.Equal(["Installer Type", "Framework", "Install Arguments", "Uninstall Arguments", "Install Context"], h.ViewModel.AnalysisRows.Select(r => r.Label));
        Assert.Equal("Predicted, not verified", h.ViewModel.AnalysisRows.Single(r => r.Label == "Uninstall Arguments").MarkerText);
    });

    [Fact]
    public void TheAnalysisNeedsTheScrapedVersionWhenTheUrlHasAToken() => OnSta(h =>
    {
        h.ViewModel.AnalyzeCommand.Execute(null);
        StaTestHelper.Flush();
        Assert.Empty(h.Service.Fetches);
        Assert.Contains("Test Scrape", h.ViewModel.AnalysisStatus);
    });

    [Fact]
    public void TheAnalysisNeedsTheDownloadRoot() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.AnalyzeCommand.Execute(null);
        StaTestHelper.Flush();
        Assert.Empty(h.Service.Fetches);
        Assert.Contains("download root", h.ViewModel.AnalysisStatus);
    }, withDownloadRoot: false);

    [Fact]
    public void ProgressAndCancelWorkOnTheAnalysis() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.AnalyzeCommand.Execute(null);
        var pending = h.Service.WaitForAnalysis(0);
        pending.Progress.Report("Reading the MSI database");
        StaTestHelper.PumpUntil(() => h.ViewModel.AnalysisProgress == "Reading the MSI database", StaTestHelper.FakeStateWait);

        h.ViewModel.CancelAnalysisCommand.Execute(null);
        StaTestHelper.PumpUntil(() => !h.ViewModel.IsBusy, StaTestHelper.FakeStateWait);
        Assert.True(pending.Token.IsCancellationRequested);
        Assert.False(h.ViewModel.HasAnalysis);
        Assert.Equal("The analysis was cancelled.", h.ViewModel.AnalysisStatus);
    });

    [Fact]
    public void ALateAnalysisResultIsDiscarded() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.AnalyzeCommand.Execute(null);
        var first = h.Service.WaitForAnalysis(0);
        h.ViewModel.AnalyzeCommand.Execute(null);
        var second = h.Service.WaitForAnalysis(1);

        first.Result.TrySetResult(FakeAddService.Result(path: "first"));
        StaTestHelper.Flush();
        Assert.False(h.ViewModel.HasAnalysis);

        second.Result.SetResult(FakeAddService.Result(path: "second"));
        StaTestHelper.PumpUntil(() => h.ViewModel.HasAnalysis, StaTestHelper.FakeStateWait);
        Assert.Equal("second", h.ViewModel.AnalyzedFile);
    });

    [Fact]
    public void AcceptCopiesOnlyTheAcceptedProposalsIntoTheFields() => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(FakeAddService.Result());
        h.ViewModel.AnalysisRows.Single(r => r.Label == "Uninstall Arguments").IsAccepted = false;
        h.ViewModel.InstallerType = "EXE";

        h.ViewModel.AcceptProposalsCommand.Execute(null);

        Assert.Equal("MSI", h.ViewModel.InstallerType);
        Assert.Equal("NativeMSI", h.ViewModel.InstallerFramework);
        Assert.Equal("/qn /norestart", h.ViewModel.InstallArgs);
        Assert.Equal("", h.ViewModel.UninstallArgs);
        Assert.Equal("Machine", h.ViewModel.InstallContext);
        Assert.Equal("Confirmed", h.ViewModel.InstallArgsMarker);
        Assert.Equal(DetectionKind.MsiProductCode, h.ViewModel.Detection.Kind);

        h.ViewModel.InstallArgs = "/qn";
        Assert.Equal("Manual", h.ViewModel.InstallArgsMarker);
    });

    [Fact]
    public void TheReviewWarnsWhileDetectionIsTheDefault() => OnSta(h =>
    {
        h.GoTo(7);
        Assert.True(h.ViewModel.ShowDetectionWarning);
        Assert.Contains("default", h.ViewModel.DetectionWarning, StringComparison.OrdinalIgnoreCase);

        h.ViewModel.Detection.Kind = DetectionKind.RegistryVersion;
        h.ViewModel.Detection.Key = @"SOFTWARE\Contoso";
        h.ViewModel.Detection.Expected = "1.0";
        Assert.False(h.ViewModel.ShowDetectionWarning);
    });

    private static AddAnalysisResult Analyzed(string type, string context = "User") => FakeAddService.Result() with
    {
        InstallerType = type,
        InstallContext = new ProposedValue<string>(Value: context, Evidence: Evidence.Confirmed, Source: "analysis"),
        Architecture = new ProposedValue<string>(Value: "ARM64", Evidence: Evidence.Confirmed, Source: "pe-header")
    };

    private static (AddAnalysisResult Reviewed, AddSaveOptions Options) SaveOnce(Harness h)
    {
        h.GoTo(7);
        var save = h.ViewModel.SaveDefinitionCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => save.IsCompleted, StaTestHelper.FakeStateWait);
        return Assert.Single(h.Service.Saves);
    }

    [Fact]
    public void ValuesNobodyAcceptedOrChanged_AreNotSentSoTheAnalysisValuesStay() => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(Analyzed("MSP"));
        foreach (var row in h.ViewModel.AnalysisRows) row.IsAccepted = false;
        h.ViewModel.AnalysisRows.Single(r => r.Label == "Framework").IsAccepted = true;
        h.ViewModel.AcceptProposalsCommand.Execute(null);

        var (_, options) = SaveOnce(h);

        Assert.Null(options.InstallerType);
        Assert.Null(options.Architecture);
        Assert.Null(options.InstallContext);
        Assert.Null(options.InstallArgs);
        Assert.Null(options.UninstallArgs);
    });

    [Theory]
    [InlineData("MSI")]
    [InlineData("EXE")]
    [InlineData("ZIP")]
    [InlineData("MSIX")]
    [InlineData("MSP")]
    [InlineData("ODT")]
    public void AnAcceptedInstallerTypeIsSent_ForEveryTypeTheAnalysisCanReturn(string type) => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(Analyzed(type));
        Assert.Equal(type, h.ViewModel.AnalysisRows.Single(r => r.Label == "Installer Type").Value);
        Assert.True(h.ViewModel.AnalysisRows.Single(r => r.Label == "Installer Type").IsChoice);
        h.ViewModel.AcceptProposalsCommand.Execute(null);

        var (_, options) = SaveOnce(h);

        Assert.Equal(type, options.InstallerType);
    });

    [Fact]
    public void TheReviewShowsTheAnalysisValuesTheSaveKeeps() => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(Analyzed("EXE"));
        foreach (var row in h.ViewModel.AnalysisRows) row.IsAccepted = false;
        h.ViewModel.AcceptProposalsCommand.Execute(null);

        var (reviewed, options) = SaveOnce(h);

        Assert.Null(options.Architecture);
        Assert.Contains("Architecture:        ARM64", h.ViewModel.ReviewSummary);
        Assert.Contains("Installer Type:      EXE", h.ViewModel.ReviewSummary);
        Assert.Contains("Install Context:     User", h.ViewModel.ReviewSummary);
        Assert.Contains($"Install Arguments:   {reviewed.InstallArguments.Value}", h.ViewModel.ReviewSummary);
        Assert.Contains($"Uninstall Arguments: {reviewed.UninstallArguments.Value}", h.ViewModel.ReviewSummary);
    });

    [Theory]
    [InlineData("MSP")]
    [InlineData("MSIX")]
    public void TheReviewOfAPatchOrAPackage_ShowsTheValuesOfTheDefinitionTheSaveBuilds(string type) => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(Analyzed(type));
        foreach (var row in h.ViewModel.AnalysisRows) row.IsAccepted = false;
        h.ViewModel.AcceptProposalsCommand.Execute(null);

        var (reviewed, options) = SaveOnce(h);
        var service = new AddFromInstallerService(new ApplicationPackagerEngine.Tests.InstallerAnalysis.FakeInstallerAnalysisService(), new DroppedInstallerAnalysisService(new MsiInspectionService()));
        var definition = service.BuildDefinition(AddFromInstallerService.WithWizardValues(reviewed, options), options, []);

        Assert.Contains($"Architecture:        {definition.Architecture}", h.ViewModel.ReviewSummary);
        Assert.Contains($"Installer Type:      {definition.InstallerType}", h.ViewModel.ReviewSummary);
        Assert.Contains($"Install Context:     {definition.InstallContext}", h.ViewModel.ReviewSummary);
        Assert.Contains($"Install Arguments:   {definition.InstallArgs}", h.ViewModel.ReviewSummary);
    });

    [Theory]
    [InlineData(Evidence.Predicted)]
    [InlineData(Evidence.None)]
    public void AnInstallerArchitectureThatIsNotConfirmed_LeavesTheArchitectureOfStep1(Evidence evidence) => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(FakeAddService.Result() with
        {
            InstallerType = "EXE",
            Architecture = evidence == Evidence.None ? null : new ProposedValue<string>(Value: "x86", Evidence: evidence, Source: "pe-header")
        });
        h.ViewModel.AcceptProposalsCommand.Execute(null);

        var (_, options) = SaveOnce(h);

        Assert.Equal("x64", options.Architecture);
        Assert.Contains("Architecture:        x64", h.ViewModel.ReviewSummary);
    });

    [Fact]
    public void ChangedValues_AreSent() => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(Analyzed("EXE", context: "Machine"));
        foreach (var row in h.ViewModel.AnalysisRows) row.IsAccepted = false;
        h.ViewModel.AcceptProposalsCommand.Execute(null);
        h.ViewModel.Architecture = "x86";
        h.ViewModel.InstallerType = "ZIP";
        h.ViewModel.InstallContext = "User";
        h.ViewModel.InstallArgs = "/S";
        h.ViewModel.UninstallArgs = "/S /remove";

        var (_, options) = SaveOnce(h);

        Assert.Equal(("x86", "ZIP", "User", "/S", "/S /remove"),
            (options.Architecture, options.InstallerType, options.InstallContext, options.InstallArgs, options.UninstallArgs));
    });

    private static AppDefinition ReadDefinition(string path) => JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(path))!;

    [Fact]
    public void SaveWritesTheDetectionAndEndsOnTheResultPanel() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.InstallerFileName = "contoso-{version}.msi";
        h.Analyze(FakeAddService.Result());
        h.ViewModel.AcceptProposalsCommand.Execute(null);
        h.GoTo(7);

        var save = h.ViewModel.SaveDefinitionCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => save.IsCompleted, StaTestHelper.FakeStateWait);

        Assert.True(h.ViewModel.IsResultVisible);
        Assert.True(h.ViewModel.Result.IsDoneDefault);
        var (reviewed, options) = Assert.Single(h.Service.Saves);
        Assert.Equal(DetectionKind.MsiProductCode, reviewed.Detection.Kind);
        Assert.False(reviewed.Detection.IsDefault);
        Assert.Equal(("/qn /norestart", "/x {ProductCode} /qn", "Machine"), (options.InstallArgs, options.UninstallArgs, options.InstallContext));
        Assert.Equal(("Contoso App", "Contoso", "x64"), (options.ApplicationName, options.Vendor, options.Architecture));
        Assert.Equal(("MSI", "NativeMSI", "contoso-{version}.msi"), (options.InstallerType, options.InstallerFramework, options.InstallerFileName));
        Assert.Equal("https://example.com/contoso-{display_version}.msi", options.DownloadUrl);
        Assert.Equal("https://example.com/releases", options.VersionScraper!.Url);
        Assert.Equal(Path.Combine(_root, "definitions"), options.DefinitionsFolder);
        Assert.Equal(@"C:\defs\contoso.json", h.ViewModel.Result.DefinitionPath);
        Assert.Equal(["contoso0001"], h.Actions.Selected);
        Assert.Empty(h.Actions.Opened);
        Assert.Empty(h.Actions.Staged);
    });

    [Fact]
    public void AnEmptyRegistryKeyIsNeverSavedAndTheResultAsksForReview() => OnSta(h =>
    {
        h.ViewModel.InstallArgs = "/S";
        h.ViewModel.Detection.Kind = DetectionKind.RegistryVersion;
        h.ViewModel.Detection.Key = "";
        h.GoTo(7);

        var save = h.ViewModel.SaveDefinitionCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => save.IsCompleted, StaTestHelper.FakeStateWait);

        var definition = ReadDefinition(h.ViewModel.Result.DefinitionPath);
        Assert.Null(definition.Detection.RegistryKeyTemplate);
        Assert.True(h.ViewModel.Result.IsWorkbenchDefault);
        Assert.Equal("Detection needs review.", h.ViewModel.Result.ReasonText);
    });

    [Theory]
    [InlineData("EXE", true)]
    [InlineData("MSI", false)]
    public void AnExeSavedWithoutAnalysisAndWithoutSilentArguments_NeedsReview(string type, bool flagged) => OnSta(h =>
    {
        h.ViewModel.InstallerType = type;
        h.ViewModel.InstallArgs = "";
        h.GoTo(7);

        var save = h.ViewModel.SaveDefinitionCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => save.IsCompleted, StaTestHelper.FakeStateWait);

        Assert.True(h.ViewModel.Result.IsWorkbenchDefault);
        Assert.Equal(flagged, h.ViewModel.Result.ReasonText.Contains(AddFromInstallerService.NoSilentSwitchReason, StringComparison.Ordinal));
    });

    [Fact]
    public void SaveAndOpenInWorkbenchOpensTheNewDefinition() => OnSta(h =>
    {
        h.GoTo(7);
        var save = h.ViewModel.SaveAndOpenWorkbenchCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => save.IsCompleted, StaTestHelper.FakeStateWait);

        var id = ReadDefinition(h.ViewModel.Result.DefinitionPath).Id;
        Assert.Equal([id], h.Actions.Opened);
        Assert.True(h.ViewModel.IsResultVisible);
        Assert.Empty(h.Actions.Staged);
    });

    [Fact]
    public void AGridThatCannotSelectTheNewRow_DoesNotFailTheSaveAfterTheDefinitionIsWritten() => OnSta(h =>
    {
        h.Actions.SelectFails = new InvalidOperationException("The grid is not loaded.");
        h.GoTo(7);

        var save = h.ViewModel.SaveDefinitionCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => save.IsCompleted, StaTestHelper.FakeStateWait);

        Assert.True(save.IsCompletedSuccessfully);
        Assert.True(h.ViewModel.IsResultVisible);
        Assert.Contains("The grid is not loaded.", h.ViewModel.Result.StageStatus);
    });

    private string Downloaded => Path.Combine(_root, "downloads", "setup.msi");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheDownloadIsDiscardedWhenTheDefinitionIsSaved_WhetherOrNotTheAnalysisWasAccepted(bool accept) => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(FakeAddService.Result());
        Assert.Empty(h.Service.Discarded);
        if (accept) h.ViewModel.AcceptProposalsCommand.Execute(null);

        var save = h.ViewModel.SaveDefinitionCommand;
        h.GoTo(7);
        var run = save.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => run.IsCompleted, StaTestHelper.FakeStateWait);

        Assert.Equal([Downloaded], h.Service.Discarded);
    });

    [Fact]
    public void AFailedSave_KeepsTheDownload() => OnSta(h =>
    {
        h.Scrape();
        h.Analyze(FakeAddService.Result());
        h.ViewModel.AcceptProposalsCommand.Execute(null);
        h.Service.SaveResult = _ => throw new AddFromInstallerRefusedException("A definition file named contoso.json already exists.");
        h.GoTo(7);

        var run = h.ViewModel.SaveDefinitionCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => run.IsCompleted, StaTestHelper.FakeStateWait);

        Assert.Empty(h.Service.Discarded);
        Assert.False(h.ViewModel.IsResultVisible);
    });

    [Fact]
    public void ACancelledAnalysisDiscardsTheDownload() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.AnalyzeCommand.Execute(null);
        h.Service.WaitForAnalysis(0);

        h.ViewModel.CancelAnalysisCommand.Execute(null);
        StaTestHelper.PumpUntil(() => !h.ViewModel.IsBusy, StaTestHelper.FakeStateWait);

        Assert.Equal([Downloaded], h.Service.Discarded);
    });

    [Fact]
    public void ARepeatedAnalysisDiscardsTheDownloadOfThePreviousRun() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.AnalyzeCommand.Execute(null);
        var first = h.Service.WaitForAnalysis(0);
        StaTestHelper.PumpUntil(() => h.ViewModel.AnalysisStatus.StartsWith("Analyzing"), StaTestHelper.FakeStateWait);

        h.ViewModel.AnalyzeCommand.Execute(null);
        h.Service.WaitForAnalysis(1);
        first.Result.TrySetResult(FakeAddService.Result());
        StaTestHelper.Flush();

        Assert.Equal([Downloaded], h.Service.Discarded);
    });

    [Fact]
    public void AFailedAnalysisDiscardsTheDownload() => OnSta(h =>
    {
        h.Scrape();
        h.ViewModel.AnalyzeCommand.Execute(null);
        h.Service.WaitForAnalysis(0).Result.SetException(new InstallerAnalysisException("The file is not an MSI database."));
        StaTestHelper.PumpUntil(() => !h.ViewModel.IsBusy, StaTestHelper.FakeStateWait);

        Assert.Equal([Downloaded], h.Service.Discarded);
    });

    [Fact]
    public void DoneStartsANewWizard() => OnSta(h =>
    {
        h.GoTo(7);
        var save = h.ViewModel.SaveDefinitionCommand.ExecuteAsync(null);
        StaTestHelper.PumpUntil(() => save.IsCompleted, StaTestHelper.FakeStateWait);

        h.ViewModel.Result.DoneCommand.Execute(null);
        Assert.False(h.ViewModel.IsResultVisible);
        Assert.Equal(1, h.ViewModel.CurrentStep);
        Assert.Equal("", h.ViewModel.ApplicationName);
    });
}

internal sealed class FakeSnackbar : Wpf.Ui.ISnackbarService
{
    public List<(string Title, string Message)> Shown { get; } = [];
    public TimeSpan DefaultTimeOut { get; set; } = TimeSpan.FromSeconds(5);
    public void SetSnackbarPresenter(Wpf.Ui.Controls.SnackbarPresenter contentPresenter) { }
    public Wpf.Ui.Controls.SnackbarPresenter? GetSnackbarPresenter() => null;
    public void Show(string title, string message, Wpf.Ui.Controls.ControlAppearance appearance, Wpf.Ui.Controls.IconElement? icon, TimeSpan timeout) =>
        Shown.Add((title, message));
}
