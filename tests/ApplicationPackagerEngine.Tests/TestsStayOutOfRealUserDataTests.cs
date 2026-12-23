using System.Reflection;
using System.Runtime.CompilerServices;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Services;
using ApplicationPackagerUI.ViewModels.Pages;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A test never writes into the real data folders of the user who runs the suite (Q-220).
/// These tests fail when the log of the Packages page, or any other reader of the data root, reaches the SRLPackr folder of that user.
/// They are in the collection of the tests that change the process environment, so no test changes the data root while they run.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class TestsStayOutOfRealUserDataTests
{
    private static string RealRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SRLPackr");

    private static bool IsUnder(string path, string root) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The real log files that hold the text: the session logs and the rolling log. Other writers cannot make this differ.</summary>
    private static List<string> RealLogsHolding(string text)
    {
        var found = new List<string>();
        var files = new List<string> { Path.Combine(RealRoot, "packr.log") };
        var logs = Path.Combine(RealRoot, "Logs");
        if (Directory.Exists(logs)) files.AddRange(Directory.GetFiles(logs, "packr-*.log"));
        foreach (var file in files.Where(File.Exists))
        {
            try { if (ReadShared(file).Contains(text, StringComparison.Ordinal)) found.Add(file); }
            catch (IOException) { }
        }
        return found;
    }

    private static PackagesViewModel NewViewModel() => (PackagesViewModel)RuntimeHelpers.GetUninitializedObject(typeof(PackagesViewModel));

    [Fact]
    public void TheSessionLogOfThePackagesPageIsNotInTheDataFolderOfTheUser()
    {
        Assert.False(IsUnder(PackagesViewModel.SessionLogFile, RealRoot), $"The session log {PackagesViewModel.SessionLogFile} is in the real data folder {RealRoot}.");
        Assert.True(IsUnder(PackagesViewModel.SessionLogFile, IsolatedLogRoot.Folder), $"The session log {PackagesViewModel.SessionLogFile} is not in the folder of this test run.");
    }

    [Fact]
    public void ALogLineGoesToTheFolderOfTheTestRunAndNotToTheRealLogFiles()
    {
        var probe = "isolation probe " + Guid.NewGuid().ToString("N");
        NewViewModel().AppendLog(probe);
        // A background task writes the lines of the log: the files hold them after the flush.
        Assert.True(PackagesViewModel.FlushLog(TimeSpan.FromSeconds(30)), "The log did not reach the disk in time.");

        Assert.True(IsUnder(PackagesViewModel.SessionLogFile, IsolatedLogRoot.Folder));
        Assert.True(File.Exists(PackagesViewModel.SessionLogFile), "The session log was not written in the folder of this test run.");
        Assert.True(File.Exists(Path.Combine(IsolatedLogRoot.Folder, "packr.log")), "The rolling log was not written in the folder of this test run.");
        // The text is unique to this call, so a real file that holds it was written by this test, whatever else writes there.
        Assert.Empty(RealLogsHolding(probe));
    }

    [Fact]
    public void EveryReaderOfTheDataRootResolveInAFolderOfTheTestRunAndNotInTheRealProfile()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var variable = Environment.GetEnvironmentVariable(AppDataPaths.DataRootVariable);
        var why = $"{AppDataPaths.DataRootVariable} is '{variable}'; the run set '{IsolatedLogRoot.DataRoot}'. A test that changed it did not restore it.";
        Assert.False(string.IsNullOrWhiteSpace(variable), $"The data root variable is empty. {why}");
        foreach (var path in new[] { AppDataPaths.LegacyRoot, AppDataPaths.Root, AppDataPaths.DefaultStagingRoot })
        {
            Assert.False(IsUnder(path, Path.Combine(local, "SRLPackr")) || IsUnder(path, Path.Combine(local, "AppPackager")), $"{path} is in the real profile. {why}");
        }
        // The site data folder falls back to %LOCALAPPDATA%\AppPackagerData when the variable is empty.
        foreach (var path in new[] { SiteDataPaths.DataRoot, SiteContext.DataRoot })
            Assert.False(IsUnder(path, Path.Combine(local, SiteDataPaths.DataRootFolderName)), $"{path} is in the real profile. {why}");
    }

    [Fact]
    public void TheFolderOfTheIntuneToolIsNotInTheRealProfile()
    {
        // The path is kept at the first use of the class. A test that built for Intune first may have kept a folder of its own, so the check is that it is not the real one.
        var field = typeof(IntuneDeploymentService).GetField("ToolFolder", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.True(field is not null, "IntuneDeploymentService has no static field ToolFolder any more; point this test at the field that holds the tool folder.");
        var folder = (string)field.GetValue(null)!;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.False(IsUnder(folder, Path.Combine(local, "SRLPackr")) || IsUnder(folder, Path.Combine(local, "AppPackager")), $"The tool folder {folder} is in the real profile.");
    }
}
