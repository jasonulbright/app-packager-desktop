using System.Windows.Threading;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;
using Microsoft.Win32;

namespace ApplicationPackagerEngine.Tests.RealFlows;

/// <summary>
/// Flow F08: a user picks an installed application on the Detection Tester page, fills a detection clause
/// from it, and runs a positive and a negative test. The page logic is real and so are the services under it:
/// the installed applications list reads the real registry, the test service reads the real registry, the
/// history is a real file and the report is a real file, both in a temp data root. Only the dialog prompts
/// are faked. The input is a real uninstall key in HKCU that the test makes and removes.
/// </summary>
public sealed class DetectionTesterChainTests : IDisposable
{
    private const string UninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string DisplayVersion = "3.8.2";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "apd-detection-chain-" + Guid.NewGuid().ToString("N"));
    private readonly string _keyName = "apd-audit-" + Guid.NewGuid().ToString("N");
    private readonly string _displayName;

    public DetectionTesterChainTests()
    {
        Directory.CreateDirectory(_root);
        _displayName = "Contoso Field Reporter " + _keyName[^8..];
    }

    public void Dispose()
    {
        RemoveKey();
        TestCleanup.DeleteDirectory(_root);
    }

    private void RemoveKey() => Registry.CurrentUser.DeleteSubKeyTree($@"{UninstallPath}\{_keyName}", throwOnMissingSubKey: false);

    private void MakeKey()
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{UninstallPath}\{_keyName}");
        key.SetValue("DisplayName", _displayName);
        key.SetValue("DisplayVersion", DisplayVersion);
        key.SetValue("Publisher", "Contoso Ltd");
        key.SetValue("UninstallString", @"""C:\Program Files\Contoso\Field Reporter\uninstall.exe"" /S");
    }

    [Fact]
    public void AnInstalledApplicationFillsAClauseThatPassesPositiveAndNegativeAndTheHistoryAndReportHoldTheTests()
    {
        var historyFolder = Path.Combine(_root, "DetectionTester");
        var reportFolder = Path.Combine(historyFolder, "Reports");
        var prompts = new FakeDetectionTesterPrompts();
        try
        {
            MakeKey();
            StaTestHelper.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var vm = new DetectionTesterViewModel(new DetectionTesterPageServices(
                    new DetectionTestService(), new DetectionHistoryStore(historyFolder), new DetectionReportWriter(reportFolder),
                    new InstalledApplicationsService(), prompts, () => null, _ => true, new RecordingDetectionLog(),
                    path => new ManifestService().Read(path)));
                var opened = vm.OnNavigatedToAsync();
                StaTestHelper.PumpUntil(() => opened.IsCompleted, StaTestHelper.DefaultWait);

                // Refresh the applications and select the one made for this test.
                vm.ApplicationFilter = _keyName[^8..];
                vm.SelectedTabIndex = 1;
                StaTestHelper.PumpUntil(() => !vm.IsLoadingApplications && vm.Applications.Count == 1, StaTestHelper.DefaultWait);
                var application = Assert.Single(vm.Applications);
                Assert.Equal(_displayName, application.Name);
                Assert.Equal(DisplayVersion, application.Version);
                Assert.EndsWith(_keyName, application.KeyPath);
                vm.SelectedApplication = application;

                // Use the application for a detection clause.
                vm.UseForDetectionCommand.Execute(null);
                Assert.Equal(DetectionTesterViewModel.RegistryKeyValue, vm.SelectedClauseType);
                Assert.Equal("HKCU", vm.SelectedHive);
                Assert.Equal("DisplayVersion", vm.ValueName);
                Assert.Equal(DisplayVersion, vm.ExpectedValue);
                Assert.EndsWith(_keyName, vm.KeyPath);

                // Positive test: the clause matches the key.
                RunAndWait(vm, historyFolder, 1);
                Assert.Equal(DetectionTesterResultState.Passed, vm.ResultState);

                // Negative test of the same clause: the key is there, so the negative test fails.
                vm.Negative = true;
                RunAndWait(vm, historyFolder, 2);
                Assert.Equal(DetectionTesterResultState.Failed, vm.ResultState);

                // Negative test of a version that is not installed: it passes.
                vm.ExpectedValue = "9.9.9";
                RunAndWait(vm, historyFolder, 3);
                Assert.Equal(DetectionTesterResultState.Passed, vm.ResultState);

                // The report is written from the history of the page.
                vm.ExportCsvCommand.Execute(null);
                StaTestHelper.PumpUntil(() => Directory.Exists(reportFolder) && Directory.GetFiles(reportFolder, "*.csv").Length == 1, StaTestHelper.DefaultWait);
                vm.ExportHtmlCommand.Execute(null);
                StaTestHelper.PumpUntil(() => Directory.GetFiles(reportFolder, "*.html").Length == 1, StaTestHelper.DefaultWait);
            });
        }
        finally
        {
            RemoveKey();
        }

        // The history file: three entries, newest first. The third test keeps the negative mode of the second, so the modes read true, true, false.
        var history = new DetectionHistoryStore(historyFolder).All();
        Assert.Equal(3, history.Count);
        Assert.Equal([true, true, false], history.Select(h => h.Negative));
        Assert.Equal([true, false, true], history.Select(h => h.Passed));
        Assert.All(history, h =>
        {
            Assert.Equal("RegistryKeyValue", h.Kind);
            Assert.Equal("CurrentUser", h.Detection.Hive);
            Assert.EndsWith(_keyName, h.Detection.RegistryKeyRelative);
            Assert.Equal("DisplayVersion", h.Detection.ValueName);
        });
        Assert.Equal("9.9.9", history[0].Detection.ExpectedValue);
        Assert.Equal(DisplayVersion, history[2].Detection.ExpectedValue);
        Assert.True(File.Exists(Path.Combine(historyFolder, DetectionHistoryStore.FileName)));

        // The report files: one row for each test, with the key and the results.
        var csv = File.ReadAllText(Assert.Single(Directory.GetFiles(reportFolder, "*.csv")));
        var rows = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, rows.Length);
        Assert.All(rows.Skip(1), row => Assert.Contains(_keyName, row));
        Assert.Equal(2, rows.Skip(1).Count(row => row.Contains("\"Passed\"", StringComparison.Ordinal)));
        Assert.Equal(1, rows.Skip(1).Count(row => row.Contains("\"Failed\"", StringComparison.Ordinal)));
        var html = File.ReadAllText(Assert.Single(Directory.GetFiles(reportFolder, "*.html")));
        Assert.Contains("Tests: 3.", html);
        Assert.Contains(_keyName, html);
        Assert.Single(prompts.OpenedFolders.Distinct());
    }

    /// <summary>Runs the clause, then waits for the result on the page and for the history file to hold the new entry.</summary>
    private static void RunAndWait(DetectionTesterViewModel vm, string historyFolder, int historyCount)
    {
        vm.RunCommand.Execute(null);
        StaTestHelper.PumpUntil(() => !vm.IsRunning && vm.ResultState != DetectionTesterResultState.None, StaTestHelper.DefaultWait);
        StaTestHelper.PumpUntil(() => new DetectionHistoryStore(historyFolder).All().Count == historyCount, StaTestHelper.DefaultWait);
    }
}
