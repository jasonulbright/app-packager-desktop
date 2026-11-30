using System.Windows;
using System.Windows.Controls;
using ApplicationPackagerEngine.Services.Supersedence;
using ApplicationPackagerUI.ViewModels.Windows;
using ApplicationPackagerUI.Views.Windows;
using Wpf.Ui.Appearance;
using static ApplicationPackagerEngine.Tests.Compliance.RenderKit;

namespace ApplicationPackagerEngine.Tests;

/// <summary>The windows that take their height from their content are as high as the content: no empty strip below the buttons and no stretched middle.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ConfirmationWindowHeightTests
{
    private const string Long = "Remove the deployment of Contoso Viewer 4.2 to the collection All Workstations of the site? Devices that have not "
        + "installed it yet will not get it, and the deployment cannot be restored with its history after this.";

    private static readonly Dictionary<string, Func<Window>> Windows = new()
    {
        ["supersedence"] = () => new SupersedenceConfirmWindow(new SupersedencePrompt("Contoso Viewer 4.2", "4.2", "Contoso Viewer 4.1", "4.1", false)),
        ["supersedence-uninstall"] = () => new SupersedenceConfirmWindow(new SupersedencePrompt("Contoso Viewer 4.2", "4.2", "Contoso Viewer 4.1", "4.1", true)),
        ["removal"] = () => new RemovalConfirmWindow(Long),
        ["removal-short"] = () => new RemovalConfirmWindow("Remove the deployment?"),
        ["staging-allowance"] = () => new StagingAllowanceWindow(@"C:\temp", "Other accounts of this computer can write to this folder."),
        ["wsus-password"] = () => new WsusPasswordWindow("Enter the password of the signing certificate."),
        ["hygiene-import"] = () => new HygieneImportWindow(new HygieneImportViewModel(ApplicationPackagerUI.ViewModels.Pages.SiteHygieneViewModel.ImportIntro, "Folder: C:\\temp\\old\nMetrics history: 42 rows.\nSetting Compliance floor: the retired dashboard raises an alert below 80 percent of compliant devices.\nSetting Refresh: every 15 minutes."))
    };

    public static TheoryData<string, ApplicationTheme> Cases()
    {
        var data = new TheoryData<string, ApplicationTheme>();
        foreach (var name in Windows.Keys)
        {
            data.Add(name, ApplicationTheme.Light);
            data.Add(name, ApplicationTheme.Dark);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheWindowIsAsHighAsItsContent(string name, ApplicationTheme theme)
    {
        WithApplication(theme, () =>
        {
            var window = Windows[name]();
            Show(window);
            try
            {
                Settle(window);
                Settle(window);
                var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
                // A grid fills the window, so its rows are added up: a stretched row would hide the extra height.
                var needed = root is Grid grid
                    ? grid.Children.OfType<FrameworkElement>().GroupBy(Grid.GetRow).Sum(row => row.Max(e => e.DesiredSize.Height))
                    : root.DesiredSize.Height;
                Assert.True(Math.Abs(window.ActualHeight - needed) <= 1.5,
                    $"{name}, {theme}: the window is {window.ActualHeight:0.#} px high and its content needs {needed:0.#} px (the content area has {root.ActualHeight:0.#} px).");
                // A window that can be resized does not get lower than its content, so its buttons stay in view.
                if (window.ResizeMode is not ResizeMode.NoResize)
                {
                    Assert.True(window.MinHeight >= needed - 1.5, $"{name}, {theme}: the window can be resized to {window.MinHeight:0.#} px and its content needs {needed:0.#} px.");
                    // At its narrowest and then its lowest, the last row still ends inside the window.
                    window.SizeToContent = SizeToContent.Manual;
                    window.Width = window.MinWidth;
                    Settle(window);
                    Settle(window);
                    window.Height = window.MinHeight;
                    Settle(window);
                    Settle(window);
                    var footer = ((Grid)root).Children.OfType<FrameworkElement>().OrderBy(Grid.GetRow).Last();
                    var bottom = footer.TransformToAncestor(window).TransformBounds(new Rect(footer.RenderSize)).Bottom;
                    Assert.True(bottom <= window.ActualHeight + 0.5 && footer.ActualHeight >= footer.DesiredSize.Height - 0.5,
                        $"{name}, {theme}, narrowest: the last row ends at {bottom:0.#} px in a window of {window.ActualWidth:0.#} x {window.ActualHeight:0.#} px.");
                }
            }
            finally { window.Close(); }
        });
    }
}
