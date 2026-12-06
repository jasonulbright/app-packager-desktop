using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Controls;
using ApplicationPackagerUI.ViewModels.Pages;
using ApplicationPackagerUI.Views.Pages;
using Wpf.Ui.Appearance;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;

namespace ApplicationPackagerEngine.Tests;

/// <summary>The menus of the Packages page (overhaul V1, phase 3c), built on a real page in both themes.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class PackagesExportCheckResultsButtonTests
{
    private static List<string> Ids(ContextMenu menu) => menu.Items.OfType<MenuItem>().Select(AutomationProperties.GetAutomationId).ToList();

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void TheMenusHoldTheCommandsThatLeftTheToolbarWithTheirTooltips(ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            System.Windows.Application.Current.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
            var viewModel = (PackagesViewModel)RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));
            viewModel.CheckMecmToolTip = "Set the site code in Settings to check ConfigMgr.";
            var page = new PackagesPage(viewModel);

            // The three checks are buttons of the page. A disabled check keeps its reason.
            page.DataContext = viewModel;
            foreach (var name in new[] { "btnCheckLatest", "btnCheckConfigMgr", "btnCheckCves" })
                Assert.False(string.IsNullOrWhiteSpace(((System.Windows.Controls.Button)page.FindName(name)).Content as string), name);
            var site = (System.Windows.Controls.Button)page.FindName("btnCheckConfigMgr");
            Assert.Equal(viewModel.CheckMecmToolTip, site.ToolTip);
            Assert.True(ToolTipService.GetShowOnDisabled(site), "A disabled check keeps its reason.");

            var more = page.BuildMoreMenu();
            Assert.Equal(["miMoreConvertFromCm", "miMoreImportFromUrl", "miShowDetails", "miShowSelected", "miClearSelection",
                "miCveReport", "miOperationHistory", "miExportCheckResults", "miSetupChecklist", "miSetup", "miShowDebugColumns"], Ids(more));
            var items = more.Items.OfType<MenuItem>().ToDictionary(AutomationProperties.GetAutomationId);
            Assert.False(items["miOperationHistory"].IsEnabled, "Operation history needs a selected row.");
            Assert.False(items["miShowDetails"].IsEnabled, "Show details needs a selected row.");
            var export = Convert.ToString(items["miExportCheckResults"].ToolTip);
            // No result yet: the tip gives the reason the item is off, not what it would do.
            Assert.Equal("Needs a Check ConfigMgr result. Run Check ConfigMgr first.", export);
            Assert.Equal(viewModel.ExportCheckResultsToolTip, export);
            Assert.Equal("Needs the running operation to finish first.", PackagesViewModel.ExportCheckResultsTipFor(true, true));
            var ready = PackagesViewModel.ExportCheckResultsTipFor(true, false);
            Assert.Equal("Saves the last Check ConfigMgr result as CSV or JSON: all selected applications or only those with an update available.", ready);
            Assert.True(ready.Split(' ').Length <= 25);

            Assert.Equal(["miAddFromWeb", "miAddFromFile", "miConvertFromCm", "miImportFromUrl"], Ids(page.BuildAddOrImportMenu()));
        });
    }

    [Fact]
    public void AMenuItemAndAButtonThatAnOperationTurnsOffGiveTheCauseAndTheBlockedLineShows()
    {
        WithApplication(ApplicationTheme.Light, () =>
        {
            System.Windows.Application.Current.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
            var viewModel = (PackagesViewModel)RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));
            void Field(string name, object value) => typeof(PackagesViewModel).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(viewModel, value);
            Field("_isOperationRunning", true);
            Field("_publishBlockedText", "Review publish is not ready. ConfigMgr: SiteCode is required. Open Settings to configure.");
            var page = new PackagesPage(viewModel);
            page.DataContext = viewModel;

            foreach (var name in new[] { "btnCheckLatest", "btnCheckCves", "btnStage", "btnOneClick" })
                Assert.Equal(PackagesViewModel.OperationRunningTip, ((System.Windows.Controls.Button)page.FindName(name)).ToolTip);
            var items = page.BuildMoreMenu().Items.OfType<MenuItem>().ToDictionary(AutomationProperties.GetAutomationId);
            Assert.Equal(PackagesViewModel.OperationRunningTip, items["miCveReport"].ToolTip);
            Assert.Equal(PackagesViewModel.OperationRunningTip, items["miMoreImportFromUrl"].ToolTip);

            // The line under the buttons shows the reasons. It has no tip: a tip that repeats the text adds nothing.
            var line = (TextBlock)page.FindName("txtPublishBlocked");
            Assert.Equal("Review publish is not ready. ConfigMgr: SiteCode is required. Open Settings to configure.", line.Text);
            Assert.Equal(System.Windows.Visibility.Visible, line.Visibility);
            Assert.Null(line.ToolTip);
        });
    }
}
