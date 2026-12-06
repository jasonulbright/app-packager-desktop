using System.Runtime.CompilerServices;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Points the data root of the whole test run at a folder of this run, before the first test starts (Q-220).
/// Code that reads <see cref="AppDataPaths.LegacyRoot"/> or <see cref="AppDataPaths.Root"/> (the session logs of the Packages page,
/// the Intune tool folder, the icon cache, the history database) then never reaches the SRLPackr or AppPackager folder of the user who
/// runs the suite. A test that sets or clears the variable itself restores the value it found, which is this one.
/// The session logs of the Packages page also get this folder directly, because their path is kept after its first use.
/// </summary>
internal static class IsolatedLogRoot
{
    /// <summary>The value of APP_PACKAGER_DATA_ROOT for the whole run.</summary>
    public static string DataRoot { get; } = Path.Combine(Path.GetTempPath(), "apkg-testdata-" + Guid.NewGuid().ToString("N"));

    /// <summary>The SRLPackr folder of this run: what <see cref="AppDataPaths.LegacyRoot"/> is while the variable has its value of the run.</summary>
    public static string Folder { get; } = Path.Combine(AppDataPaths.ScopeRootToCurrentUser(DataRoot), "SRLPackr");

    [ModuleInitializer]
    internal static void Initialize()
    {
        var before = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, DataRoot);
        PackagesViewModel.UseLogRoot(Folder);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, before);
            // Pooled database connections keep their files open until the pools are cleared.
            try { System.Data.SQLite.SQLiteConnection.ClearAllPools(); } catch { }
            try { Directory.Delete(DataRoot, true); } catch { }
        };
    }
}
