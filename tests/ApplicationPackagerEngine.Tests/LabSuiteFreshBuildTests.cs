using System.Diagnostics;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 9 (G7) and delta review 10 (H5). The lab runs use a test assembly that was built on the development computer. A file that changed after that build is
/// not in the assembly, so a run reads the old code and the old texts. The build step (tools/lab-tests/Build-ForLab.ps1) records the SHA-256 hash of every input file and of every
/// built assembly, and tools/lab-tests/Assert-FreshBuild.ps1 compares the hashes on the files that the run reads. Write times decide nothing. These tests run the real scripts in
/// Windows PowerShell on a folder with the layout of the repository.
/// </summary>
public sealed class LabSuiteFreshBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("apd-fresh-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Tools(string name) => Path.Combine(CatalogServiceTests.RepositoryRoot(), "tools", "lab-tests", name);

    private string Put(string relative, string content = "x", DateTime? utc = null)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (utc is { } time) File.SetLastWriteTimeUtc(path, time);
        return path;
    }

    private const string Dll = "tests/ApplicationPackagerEngine.Tests/bin/Release/net10.0-windows/ApplicationPackagerEngine.Tests.dll";
    private const string ProductDll = "src/App/bin/Release/net10.0-windows/App.dll";

    /// <summary>A tree with a product source, a page, a definition, a test, a doc, both built assemblies and a manifest that records them.</summary>
    private async Task Build()
    {
        Put("src/App/Texts.cs", "class A {}");
        Put("src/App/Page.xaml", "<Page/>");
        Put("src/App/Definitions/a.json", "{}");
        Put("tests/ApplicationPackagerEngine.Tests/ATests.cs", "class T {}");
        Put("docs/core/page.md", "# Page");
        Put("README.md", "# Readme");
        Put(ProductDll, "product-v1");
        Put(Dll, "tests-v1");
        var (exit, output) = await Powershell($". '{Tools("Assert-FreshBuild.ps1")}'; $m = New-BuildManifest '{_root}' -WithOutput; Set-Content -LiteralPath '{Path.Combine(_root, "build-manifest.json")}' -Value ($m | ConvertTo-Json -Depth 4) -Encoding UTF8");
        Assert.True(exit == 0, output);
    }

    internal static async Task<(int Exit, string Output)> Powershell(string command)
    {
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

    private Task<(int Exit, string Output)> Check() =>
        Powershell($". '{Tools("Assert-FreshBuild.ps1")}'; try {{ Assert-FreshBuild -Root '{_root}'; 'FRESH' }} catch {{ 'STALE: ' + $_.Exception.Message; exit 3 }}");

    private static void AssertStale((int Exit, string Output) result, string name)
    {
        Assert.Equal(3, result.Exit);
        Assert.Contains("STALE", result.Output, StringComparison.Ordinal);
        Assert.Contains(name, result.Output, StringComparison.Ordinal);
        Assert.Contains("Build-ForLab.ps1", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATreeThatMatchesItsManifestPasses()
    {
        await Build();
        // A file in obj or bin that is no assembly is output, not an input.
        Put("src/App/obj/Generated.cs", "generated");
        var (exit, output) = await Check();
        Assert.True(exit == 0 && output.Contains("FRESH", StringComparison.Ordinal), output);
    }

    [Theory]
    [InlineData("src/App/Texts.cs")]
    [InlineData("src/App/Page.xaml")]
    [InlineData("src/App/Definitions/a.json")]
    [InlineData("tests/ApplicationPackagerEngine.Tests/ATests.cs")]
    [InlineData("docs/core/page.md")]
    [InlineData("README.md")]
    public async Task AFileWhoseContentChangedStopsTheRunAndNamesTheFile(string changed)
    {
        await Build();
        Put(changed, "changed after the build");
        AssertStale(await Check(), Path.GetFileName(changed));
    }

    [Fact]
    public async Task AFileWithAnOldWriteTimeButNewContentStopsTheRun()
    {
        // A copy that keeps the old time (robocopy, an unpacked zip) can carry new content: the time proves nothing.
        await Build();
        Put("src/App/Texts.cs", "class A { int NewMember; }", new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        AssertStale(await Check(), "Texts.cs");
    }

    [Fact]
    public async Task AFileWithANewWriteTimeButTheSameContentPasses()
    {
        // git checkout, rebase and stash pop set a new time on a file that did not change. That is no reason to stop.
        await Build();
        File.SetLastWriteTimeUtc(Path.Combine(_root, "src", "App", "Texts.cs"), DateTime.UtcNow.AddHours(5));
        File.SetLastWriteTimeUtc(Path.Combine(_root, "docs", "core", "page.md"), DateTime.UtcNow.AddHours(5));
        var (exit, output) = await Check();
        Assert.True(exit == 0 && output.Contains("FRESH", StringComparison.Ordinal), output);
    }

    [Theory]
    [InlineData("src/App/Fonts/a.ttf")]
    [InlineData("src/App/Images/a.ico")]
    [InlineData("src/App/Images/a.png")]
    [InlineData("src/App/Scripts/a.psm1")]
    [InlineData("src/App/Scripts/a.psd1")]
    [InlineData("src/App/Data/a.xml")]
    [InlineData("src/App/Data/a.txt")]
    [InlineData("src/App/Data/a.html")]
    [InlineData("src/App/Data/a.sql")]
    [InlineData("tests/ApplicationPackagerEngine.Tests/Fixtures/a.bin")]
    [InlineData("tools/lab-tests/Extra.ps1")]
    [InlineData("docs/images/a.png")]
    [InlineData("Directory.Build.props")]
    [InlineData("global.json")]
    [InlineData("Directory.Packages.props")]
    public async Task ANewFileOfAnyKindStopsTheRun(string added)
    {
        await Build();
        Put(added, "new");
        AssertStale(await Check(), Path.GetFileName(added));
    }

    [Theory]
    [InlineData("src/App/Fonts/a.ttf")]
    [InlineData("src/App/Data/a.xml")]
    [InlineData("Directory.Build.props")]
    [InlineData("global.json")]
    public async Task AChangedFileOfAnyKindStopsTheRun(string name)
    {
        Put(name, "one");
        await Build();
        Put(name, "two");
        AssertStale(await Check(), Path.GetFileName(name));
    }

    [Fact]
    public async Task AMissingInputFileStopsTheRun()
    {
        await Build();
        File.Delete(Path.Combine(_root, "src", "App", "Page.xaml"));
        AssertStale(await Check(), "Page.xaml");
    }

    [Theory]
    [InlineData(ProductDll)]
    [InlineData(Dll)]
    public async Task ABuiltAssemblyThatIsNotTheRecordedOneStopsTheRun(string assembly)
    {
        // Only a source of the product changed and the test assembly was not built again, or the copy holds another build: the hash of the assembly differs from the record.
        await Build();
        Put(assembly, "another build");
        AssertStale(await Check(), Path.GetFileName(assembly));
    }

    [Fact]
    public async Task ARunWithNoManifestStops()
    {
        await Build();
        File.Delete(Path.Combine(_root, "build-manifest.json"));
        AssertStale(await Check(), "build-manifest.json");
    }

    [Fact]
    public void TheLabSuiteScriptChecksTheBuildBeforeItListsTheTests()
    {
        var text = File.ReadAllText(Tools("Run-LabSuite.ps1"));
        var check = text.IndexOf("Assert-FreshBuild -Root", StringComparison.Ordinal);
        Assert.True(check > 0, "Run-LabSuite.ps1 does not check the build.");
        Assert.True(check < text.IndexOf("--ListTests", StringComparison.Ordinal), "The check must run before the list of the tests.");
    }

    [Fact]
    public void TheInSessionScriptChecksTheBuildBeforeItOpensASessionWhenTheCommandRunsTests()
    {
        var text = File.ReadAllText(Tools("Run-InSession.ps1"));
        var check = text.IndexOf("Assert-FreshBuild -Root $Folder", StringComparison.Ordinal);
        Assert.True(check > 0, "Run-InSession.ps1 does not check the build.");
        Assert.True(check < text.IndexOf("New-PSSession", StringComparison.Ordinal), "The check must run before the first remote session.");
        // The check applies to a command that names a test assembly, vstest, dotnet test or the lab suite script, and only to those.
        var condition = text[(text.IndexOf("if ($Command -match", StringComparison.Ordinal))..check];
        foreach (var named in new[] { "Tests", "vstest", "dotnet", "Run-LabSuite" })
            Assert.Contains(named, condition, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheBuildStepWritesTheManifestAfterABuildThatPassedAndRefusesAFileThatChangedDuringIt()
    {
        Put("src/App/Texts.cs", "class A {}");
        Put("tests/ApplicationPackagerEngine.Tests/ATests.cs", "class T {}");
        Put("tests/ApplicationPackagerEngine.Tests/ApplicationPackagerEngine.Tests.csproj", "<Project/>");
        // A stand-in for dotnet: it writes the assembly and, when the file build-edit exists, it also changes a source file while it runs.
        var bin = Path.Combine(_root, "tests", "ApplicationPackagerEngine.Tests", "bin", "Release", "net10.0-windows");
        var stubLines = new[]
        {
            "@echo off",
            $"if not exist \"{bin}\" mkdir \"{bin}\"",
            $"echo built> \"{Path.Combine(_root, Dll.Replace('/', Path.DirectorySeparatorChar))}\"",
            $"if exist \"{Path.Combine(_root, "build-edit")}\" echo edited> \"{Path.Combine(_root, "src", "App", "Texts.cs")}\"",
            "exit /b %BUILDEXIT%"
        };
        var stub = Put("stub-dotnet.cmd", string.Join(Environment.NewLine, stubLines) + Environment.NewLine);
        var run = $"$env:BUILDEXIT = '0'; try {{ & '{Tools("Build-ForLab.ps1")}' -Root '{_root}' -DotNet '{stub}'; 'DONE' }} catch {{ 'FAILED: ' + $_.Exception.Message; exit 3 }}";
        var (exit, output) = await Powershell(run);
        Assert.True(exit == 0 && output.Contains("DONE", StringComparison.Ordinal), output);
        var manifest = File.ReadAllText(Path.Combine(_root, "build-manifest.json"));
        Assert.Contains("src/App/Texts.cs", manifest, StringComparison.Ordinal);
        Assert.Contains("ApplicationPackagerEngine.Tests.dll", manifest, StringComparison.Ordinal);
        var (freshExit, fresh) = await Check();
        Assert.True(freshExit == 0, fresh);

        // A file that changes while the build runs: no manifest is written, and the old one stays the old one.
        File.Delete(Path.Combine(_root, "build-manifest.json"));
        File.WriteAllText(Path.Combine(_root, "build-edit"), "1");
        var (editExit, edit) = await Powershell(run);
        Assert.Equal(3, editExit);
        Assert.Contains("changed while the build ran", edit, StringComparison.Ordinal);
        Assert.Contains("Texts.cs", edit, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root, "build-manifest.json")));

        // A build that fails writes no manifest either.
        File.Delete(Path.Combine(_root, "build-edit"));
        var (failExit, failed) = await Powershell(run.Replace("$env:BUILDEXIT = '0'", "$env:BUILDEXIT = '1'", StringComparison.Ordinal));
        Assert.Equal(3, failExit);
        Assert.Contains("build failed", failed, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_root, "build-manifest.json")));
    }
}
