using System.Runtime.CompilerServices;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Points the session logs of the Packages page at a folder of this test run, before the first test starts.
/// Many tests run commands of the view model, and each command writes log lines. Without this, those lines
/// go to the SRLPackr folder of the user who runs the suite (Q-220).
/// </summary>
internal static class IsolatedLogRoot
{
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "apkg-testlogs-" + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void Initialize()
    {
        PackagesViewModel.UseLogRoot(Folder);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(Folder, true); } catch { }
        };
    }
}
