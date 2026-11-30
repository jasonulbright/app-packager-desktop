using System.Windows;
using System.Windows.Controls;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Tests.Compliance;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;
using Wpf.Ui.Appearance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Two defects of a PS1 publish on a computer that is not the SMS Provider.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class PublishLabFindingsTests
{
    [Fact]
    public void APs1PackagerGetsTheSmsProviderOfSettings()
    {
        var environment = PackagerExecutionService.ChildEnvironment(null, new AppSettings { ProviderMachine = " cm01.contoso.com " });

        Assert.Equal("cm01.contoso.com", environment["APP_PACKAGER_CM_PROVIDER"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void WithNoProviderInSettingsAnInheritedVariableIsNotOverwritten(string provider) =>
        Assert.False(PackagerExecutionService.ChildEnvironment(null, new AppSettings { ProviderMachine = provider })
            .ContainsKey("APP_PACKAGER_CM_PROVIDER"));

    [Theory]
    [InlineData("2.62", "", false, "2.62")]
    [InlineData("2.0", "3.0", false, "2.0")]
    [InlineData("2.0", "3.0", true, "3.0")]
    [InlineData("2.0", null, true, "2.0")]
    [InlineData("", "3.0", false, "3.0")]
    public void TheVersionColumnOfTheResultsIsNotEmptyForARowThatWasNeverChecked(string published, string? latest, bool several, string shown) =>
        Assert.Equal(shown, ApplicationPackagerUI.ViewModels.Pages.PackagesViewModel.ResultVersion(
            new PublishRowResult("a", published, []), latest, several));

    [Theory]
    [InlineData("Download failed after 2 attempts: https://x/y.exe\r\n at Foo", "stage failed: Download failed after 2 attempts: https://x/y.exe")]
    [InlineData("\n\n  Exit code 3 ", "stage failed: Exit code 3")]
    [InlineData("", "stage failed")]
    [InlineData(null, "stage failed")]
    public void AOneClickRowWhoseStageFailedSaysWhy(string? stdErr, string reason) =>
        Assert.Equal(reason, OneClickRowRunner.StageFailedReason(stdErr));

    [Theory]
    [InlineData(ApplicationTheme.Light)]
    [InlineData(ApplicationTheme.Dark)]
    public void AVeryLongResultKeepsTheRowOnScreenAndTheTooltipHoldsAllOfIt(ApplicationTheme theme)
    {
        RenderKit.WithApplication(theme, () =>
        {
            var message = string.Join("\n", Enumerable.Range(1, 60).Select(i => $"[ERROR] line {i} of the output of a packager script that failed."));
            var rows = new List<(string, PublishRowResult)>
            {
                ("Alpha", new PublishRowResult("a", "2.0", [new PublishDestinationResult("ConfigMgr", PublishDestinationKind.Failed, "", message)]))
            };
            var window = new PublishResultsWindow(new PublishResultsViewModel(rows, false, ["ConfigMgr"]));
            RenderKit.Show(window);
            try
            {
                RenderKit.Settle(window);
                var grid = RenderKit.ById<System.Windows.Controls.DataGrid>(window, "gridResultsMatrix");
                var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.True(row.ActualHeight <= PublishResultsWindow.ResultTextMaxHeight + 24, $"row height {row.ActualHeight}");
                var text = Texts(row).Single(t => t.Text.StartsWith("[ERROR] line 1 ", StringComparison.Ordinal));
                Assert.Equal(message, (string)text.ToolTip);
            }
            finally { window.Close(); }
        });
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is TextBlock text) yield return text;
            foreach (var inner in Texts(child)) yield return inner;
        }
    }
}
