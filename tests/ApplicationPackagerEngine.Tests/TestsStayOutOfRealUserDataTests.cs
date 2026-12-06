using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A test never writes into the real data folders of the user who runs the suite (Q-220).
/// These tests fail when the log of the Packages page reaches the SRLPackr folder of that user.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class TestsStayOutOfRealUserDataTests
{
    private static string RealRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SRLPackr");

    /// <summary>What the folder holds now: each file with its length and write time, and the folder itself.</summary>
    private static string Snapshot(string root)
    {
        if (!Directory.Exists(root)) return "(no folder)";
        var files = new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)
            .OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(f => $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}");
        return $"{Directory.GetLastWriteTimeUtc(root).Ticks}{Environment.NewLine}{string.Join(Environment.NewLine, files)}";
    }

    private static bool IsUnder(string path, string root) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void TheSessionLogOfThePackagesPageIsNotInTheDataFolderOfTheUser()
    {
        Assert.False(IsUnder(PackagesViewModel.SessionLogFile, RealRoot), $"The session log {PackagesViewModel.SessionLogFile} is in the real data folder {RealRoot}.");
        Assert.True(IsUnder(PackagesViewModel.SessionLogFile, IsolatedLogRoot.Folder), $"The session log {PackagesViewModel.SessionLogFile} is not in the folder of this test run.");
    }

    [Fact]
    public void ALogLineIsWrittenToTheFolderOfTheTestRunAndLeavesTheRealFolderAsItWas()
    {
        var before = Snapshot(RealRoot);
        var viewModel = (PackagesViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));
        viewModel.AppendLog("isolation probe " + Guid.NewGuid().ToString("N"));

        Assert.True(File.Exists(PackagesViewModel.SessionLogFile), "The session log was not written in the folder of this test run.");
        Assert.Contains("isolation probe", File.ReadAllText(PackagesViewModel.SessionLogFile));
        Assert.True(File.Exists(Path.Combine(IsolatedLogRoot.Folder, "packr.log")), "The rolling log was not written in the folder of this test run.");
        Assert.Equal(before, Snapshot(RealRoot));
    }

    [Fact]
    public void TheLogRootCanBeChangedAndGoesBackToTheFolderOfTheTestRun()
    {
        var other = Path.Combine(Path.GetTempPath(), "apkg-logroot-" + Guid.NewGuid().ToString("N"));
        try
        {
            PackagesViewModel.UseLogRoot(other);
            var viewModel = (PackagesViewModel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));
            viewModel.AppendLog("other root");
            Assert.True(IsUnder(PackagesViewModel.SessionLogFile, other));
            Assert.Contains("other root", File.ReadAllText(PackagesViewModel.SessionLogFile));
        }
        finally
        {
            PackagesViewModel.UseLogRoot(IsolatedLogRoot.Folder);
            try { Directory.Delete(other, true); } catch { }
        }
    }
}
