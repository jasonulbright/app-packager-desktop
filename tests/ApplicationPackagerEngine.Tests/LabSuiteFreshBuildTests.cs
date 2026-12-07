using System.Diagnostics;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 9 (G7). The lab runs use a test assembly that was built on the development computer. A source file that changed after that build is not in the
/// assembly, so a run reads the old code and the old texts. tools/lab-tests/Assert-FreshBuild.ps1 stops such a run. These tests run the real script in Windows PowerShell
/// on a folder with the layout of the repository.
/// </summary>
public sealed class LabSuiteFreshBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("apd-fresh-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Script() => Path.Combine(CatalogServiceTests.RepositoryRoot(), "tools", "lab-tests", "Assert-FreshBuild.ps1");

    private string Touch(string relative, DateTime utc)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, utc);
        return path;
    }

    private const string Dll = "tests/ApplicationPackagerEngine.Tests/bin/Release/net10.0-windows/ApplicationPackagerEngine.Tests.dll";

    private async Task<(int Exit, string Output)> Run()
    {
        var command = $". '{Script()}'; try {{ Assert-FreshBuild -Root '{_root}'; 'FRESH' }} catch {{ 'STALE: ' + $_.Exception.Message; exit 3 }}";
        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command })
            start.ArgumentList.Add(a);
        WindowsPowerShellHost.ApplyLogonModulePath(start);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(limit.Token);
        return (process.ExitCode, await stdout + await stderr);
    }

    [Fact]
    public async Task ABuildThatIsNewerThanEverySourceFilePasses()
    {
        var built = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        Touch("src/App/Texts.cs", built.AddMinutes(-30));
        Touch("src/App/Page.xaml", built.AddMinutes(-5));
        Touch("tests/ApplicationPackagerEngine.Tests/ATests.cs", built.AddMinutes(-1));
        Touch(Dll, built);
        // A file in obj or bin is output, not a source.
        Touch("src/App/obj/Generated.cs", built.AddHours(2));
        var (exit, output) = await Run();
        Assert.True(exit == 0 && output.Contains("FRESH", StringComparison.Ordinal), output);
    }

    [Theory]
    [InlineData("src/App/Texts.cs")]
    [InlineData("src/App/Page.xaml")]
    [InlineData("src/App/Definitions/a.json")]
    [InlineData("tests/ApplicationPackagerEngine.Tests/ATests.cs")]
    public async Task ASourceFileThatChangedAfterTheBuildStopsTheRunAndNamesTheFile(string changed)
    {
        var built = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        Touch("src/App/Texts.cs", built.AddMinutes(-30));
        Touch(Dll, built);
        Touch(changed, built.AddMinutes(10));
        var (exit, output) = await Run();
        Assert.Equal(3, exit);
        Assert.Contains("STALE", output, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(changed), output, StringComparison.Ordinal);
        Assert.Contains("dotnet build -c Release", output, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLabSuiteScriptChecksTheBuildBeforeItListsTheTests()
    {
        var text = File.ReadAllText(Path.Combine(CatalogServiceTests.RepositoryRoot(), "tools", "lab-tests", "Run-LabSuite.ps1"));
        var check = text.IndexOf("Assert-FreshBuild -Root", StringComparison.Ordinal);
        Assert.True(check > 0, "Run-LabSuite.ps1 does not check the build.");
        Assert.True(check < text.IndexOf("--ListTests", StringComparison.Ordinal), "The check must run before the list of the tests.");
    }
}
