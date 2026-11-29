using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ApplicationPackagerUI.Views.Pages;
using ApplicationPackagerUI.Views.Windows;

namespace MockProof;

/// <summary>
/// The real-* scenes copy the screen of the session (CopyFromScreen) with the main window maximized, as a user sees the application. They have
/// no mock. They show the text smoothing of the window, of a window over it, of a menu and of the text boxes of Settings.
/// </summary>
internal sealed partial class Scene
{
    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Tree(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private async Task<BitmapSource> OnTheScreen(Func<Task> show)
    {
        _main.MinWidth = _main.MinHeight = 0;
        _main.MaxWidth = _main.MaxHeight = double.PositiveInfinity;
        _main.Topmost = true;
        _main.WindowState = WindowState.Maximized;
        _main.Activate();
        try
        {
            await show();
            await SettleAsync();
            RealScreen.Describe(_main);
            return RealScreen.Screen();
        }
        finally
        {
            _main.WindowState = WindowState.Normal;
            _main.Topmost = false;
            Size(_main, Program.Width, Program.Height, false);
            await FitContentAsync(_main);
        }
    }

    [Screen("real-main")]
    private Task<BitmapSource> RealMain() => OnTheScreen(async () =>
    {
        ShowPackages();
        await SettleAsync();
    });

    /// <summary>The More menu of App Packager, open over the maximized window.</summary>
    private ContextMenu? _menu;

    private async Task ShowMoreMenu()
    {
        ShowPackages();
        await SettleAsync();
        var page = Tree(_main).OfType<PackagesPage>().First(p => p.IsVisible);
        var more = Tree(page).OfType<System.Windows.Controls.Button>().First(b => b.Name == "btnMore");
        _menu = page.BuildMoreMenu();
        _menu.PlacementTarget = more;
        _menu.Placement = PlacementMode.Bottom;
        _menu.IsOpen = true;
    }

    [Screen("real-menu")]
    private async Task<BitmapSource> RealMenu()
    {
        try { return await OnTheScreen(ShowMoreMenu); }
        finally { if (_menu is not null) _menu.IsOpen = false; }
    }
    [Screen("real-publish")]
    private async Task<BitmapSource> RealPublish()
    {
        PublishReviewWindow? window = null;
        try
        {
            return await OnTheScreen(async () =>
            {
                ShowPackages();
                await SettleAsync();
                window = new PublishReviewWindow(Review(false)) { Owner = _main, Topmost = true };
                window.Show();
                window.Activate();
            });
        }
        finally { window?.Close(); }
    }

    [Screen("real-settings")]
    private Task<BitmapSource> RealSettings() => OnTheScreen(async () =>
    {
        _main.GetNavigation().Navigate(typeof(ApplicationPackagerUI.Views.Pages.SettingsPage));
        await SettleAsync();
    });
}
