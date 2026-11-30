using System.Windows.Media.Imaging;

namespace MockProof;

internal sealed partial class Scene
{
    private void ShowPackages()
    {
        _main.GetNavigation().Navigate(typeof(ApplicationPackagerUI.Views.Pages.PackagesPage));
        _packages.MecmConnectionStatus = "Testing...";
        _packages.MecmConnectionStatus = "Connected";
        // Some screens write their own status line: every screen starts with the one of the mock.
        _packages.StatusText = MockData.LastCheck;
    }

    [Screen("refine")]
    private async Task<BitmapSource> Refine()
    {
        ShowPackages();
        await SettleAsync();
        return Capture(_main);
    }
}
