using System.Diagnostics;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.CmImport;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The child processes of the engine: each is started from the System32 folder, is tracked for the close-window stop, never waits for
/// input, and is ended with its tree on a cancel or on its time limit. The processes are real.
/// </summary>
[Collection(TrackedChildrenCollection.Name)]
public sealed class ProcessHandlingTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(90);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-proc-" + Guid.NewGuid().ToString("N")[..8]);

    public ProcessHandlingTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static string System32(params string[] parts) => Path.Combine([Environment.SystemDirectory, .. parts]);

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>A Windows PowerShell child that writes its id to a marker file and then sleeps; the id comes back when the marker exists.</summary>
    private ProcessStartInfo SleepingChild(out string marker)
    {
        marker = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".pid");
        var startInfo = new ProcessStartInfo(WindowsPowerShellHost.ExecutableName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", $"Set-Content -LiteralPath '{marker}' -Value $PID; Start-Sleep -Seconds 300" })
            startInfo.ArgumentList.Add(argument);
        return startInfo;
    }

    private static async Task<int> ReadPidAsync(string marker)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (File.Exists(marker) && int.TryParse(File.ReadAllText(marker).Trim(), out var pid)) return pid;
            }
            catch (IOException) { }
            await Task.Delay(100);
        }
        throw new TimeoutException("The child did not write its id.");
    }

    // ---- program paths ----------------------------------------------------

    [Fact]
    public void EveryProgramTheEngineStartsByNameHasItsFullSystemPath()
    {
        Assert.Equal(System32("WindowsPowerShell", "v1.0", "powershell.exe"), WindowsPowerShellHost.ExecutableName);
        Assert.Equal(System32("WindowsPowerShell", "v1.0", "powershell.exe"), WindowsPowerShellHost.BuildStartInfo(@"C:\Temp\a.ps1").FileName);
        Assert.Equal(System32("curl.exe"), CurlProcess.BuildStartInfo(["--silent"], "https://example.test/a", false).FileName);
        Assert.Equal(System32("robocopy.exe"), CmImportStage.CopyStartInfo(@"C:\a", @"C:\b\Content").FileName);
        Assert.Equal(System32("WindowsPowerShell", "v1.0", "powershell.exe"),
            ApplicationPackagerUI.Services.MecmQueryService.BuildStartInfo(@"C:\t\q.ps1", "MCM", null, "App").FileName);
        Assert.Equal(System32("WindowsPowerShell", "v1.0", "powershell.exe"),
            ApplicationPackagerUI.Services.PackagerExecutionService.ChildStartInfo(["-NoProfile"], null).FileName);
        Assert.All(new[] { WindowsPowerShellHost.ExecutableName, SystemPrograms.Curl, SystemPrograms.Robocopy, SystemPrograms.Cmd }, path => Assert.True(File.Exists(path), path));
    }

    [Fact]
    public void NoSourceFileStartsAProgramByBareName()
    {
        // A start by bare name searches the application folder and the current folder before System32, so a planted file would run in its place.
        var src = Path.Combine(Compliance.CatalogServiceTests.RepositoryRoot(), "src");
        var bare = new System.Text.RegularExpressions.Regex(
            @"(?:ProcessStartInfo\(|FileName\s*=|Process\.Start\()\s*""(?:[^""\\/:\s]+\.exe|(?:cmd|powershell|pwsh|curl|robocopy|explorer|expand|msiexec|reg|wusa|schtasks|taskkill|7z|gh|git))""", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadLines(f).Select((line, index) => (File: Path.GetFileName(f), Line: index + 1, Text: line)))
            .Where(l => bare.IsMatch(l.Text))
            .Select(l => $"{l.File}:{l.Line}")
            .ToList();

        Assert.Empty(offenders);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), SystemPrograms.Explorer);
        Assert.True(File.Exists(SystemPrograms.Explorer), SystemPrograms.Explorer);
    }

    // ---- Windows PowerShell host -----------------------------------------

    [Fact]
    public void TheHostNeverAsksForInput() =>
        Assert.Contains("-NonInteractive", WindowsPowerShellHost.BuildStartInfo(@"C:\Temp\a.ps1").Arguments.Split(' '));

    [Fact]
    public async Task AScriptThatPromptsFailsInsteadOfWaiting()
    {
        // The time limit stops a child that waits for input, so a failure of this rule ends the test and leaves no child.
        var run = await PowerShellChild.RunAsync(
            "$ErrorActionPreference = 'Stop'\r\nRead-Host 'name'\r\nWrite-Output 'after'", "ap-host-prompt", limit: Limit);

        Assert.NotEqual(0, run.ExitCode);
        Assert.DoesNotContain("after", run.StdOut);
    }

    [Fact]
    public async Task AScriptThatReadsInputWithNoneGivenGetsEndOfInput()
    {
        var run = await PowerShellChild.RunAsync(
            "$line = [Console]::In.ReadLine()\r\nWrite-Output ('line ' + ($null -eq $line))", "ap-host-eof", limit: Limit);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("line True", run.StdOut);
    }

    [Fact]
    public async Task TheHostChildIsTrackedWhileItRunsAndEndedByTheCloseWindowStop()
    {
        var tracked = false;
        var pid = 0;
        using var cts = new CancellationTokenSource();
        var running = WindowsPowerShellHost.RunAsync(
            "Write-Output $PID\r\nStart-Sleep -Seconds 300", line =>
            {
                if (!int.TryParse(line, out pid)) return;
                tracked = RunChildProcesses.Ids.Contains(pid);
                RunChildProcesses.KillAll();
            }, cts.Token, "ap-host-track", timeout: Limit);

        // The close-window stop ends the child, so the run ends without a cancel and without waiting for the script.
        await running.WaitAsync(Limit);

        Assert.True(tracked, "the Windows PowerShell child was not tracked");
        Assert.False(IsRunning(pid));
    }

    [Fact]
    public async Task AProgressCallbackThatThrowsDoesNotStopTheReader()
    {
        var calls = 0;
        // The count starts again with each child, so a second start after a crash of the child does not add to the first.
        var run = await PowerShellChild.RunAsync(() =>
        {
            calls = 0;
            return WindowsPowerShellHost.RunAsync(
                "1..3000 | ForEach-Object { Write-Output ('line ' + $_ + ' ' + ('x' * 90)) }", _ => { calls++; throw new InvalidOperationException(); },
                default, "ap-host-callback", timeout: Limit);
        });

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(3000, calls);
        Assert.Equal(3000, run.StdOut.Split(Environment.NewLine).Length);
    }

    [Fact]
    public async Task NonAsciiOutputKeepsItsCharactersForAScriptWithAndWithoutAParamBlock()
    {
        var plain = await PowerShellChild.RunAsync(
            "Write-Output ([string][char]0x20AC + [char]0x4E2D)", "ap-host-utf8", limit: Limit);
        var withParam = await PowerShellChild.RunAsync(
            "param([string]$A)\r\nWrite-Output ($A + [char]0x20AC + [char]0x4E2D)", "ap-host-utf8", ["-A", "a"], limit: Limit);
        var withBlock = await PowerShellChild.RunAsync(
            "[CmdletBinding()]\r\nparam()\r\nWrite-Output 'ascii'", "ap-host-utf8", limit: Limit);

        Assert.Equal("\u20AC\u4E2D", plain.StdOut);
        Assert.Equal("a\u20AC\u4E2D", withParam.StdOut);
        Assert.Equal("ascii", withBlock.StdOut);
    }

    // ---- IntuneWinAppUtil ------------------------------------------------

    [Fact]
    public async Task ACancelledContentPrepToolIsEnded()
    {
        var info = SleepingChild(out var marker);
        using var cts = new CancellationTokenSource();
        var running = IntuneWinToolService.RunToolAsync(info, 300, cts.Token);
        var pid = await ReadPidAsync(marker);
        Assert.True(IsRunning(pid));

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Limit));
        Assert.False(IsRunning(pid), "the content prep tool is still running after the cancel");
    }

    [Fact]
    public async Task AContentPrepToolThatOverrunsItsTimeIsEndedWithATimeoutError()
    {
        var info = SleepingChild(out var marker);
        var running = IntuneWinToolService.RunToolAsync(info, 30, default);

        var ex = await Assert.ThrowsAsync<TimeoutException>(() => running.WaitAsync(Limit));

        Assert.Contains("did not finish within 30s", ex.Message);
        Assert.False(IsRunning(await ReadPidAsync(marker)));
    }

    // ---- 7-Zip listing ---------------------------------------------------

    private string FakeSevenZip(string body)
    {
        var path = Path.Combine(_root, "7z-fake-" + Guid.NewGuid().ToString("N")[..6] + ".cmd");
        File.WriteAllText(path, "@echo off\r\n" + body + "\r\n");
        return path;
    }

    private string Archive()
    {
        var path = Path.Combine(_root, "setup.exe");
        File.WriteAllBytes(path, [0x4D, 0x5A]);
        return path;
    }

    [Fact]
    public async Task ASevenZipThatWritesMoreStandardErrorThanThePipeHoldsStillEnds()
    {
        var tool = FakeSevenZip("for /L %%i in (1,1,2000) do echo EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE>&2\r\necho done");

        var list = await new ArchiveExtractionService(tool).ListAsync(Archive()).WaitAsync(Limit);

        Assert.True(list.Success, list.ErrorMessage);
    }

    [Fact]
    public async Task ASevenZipListingThatDoesNotEndIsStoppedAtItsTimeLimit()
    {
        var tool = FakeSevenZip("ping -n 120 127.0.0.1 >nul");

        var list = await new ArchiveExtractionService(tool) { ListTimeout = TimeSpan.FromSeconds(3) }.ListAsync(Archive()).WaitAsync(Limit);

        Assert.False(list.Success);
        Assert.Contains("did not finish listing", list.ErrorMessage);
    }

    [Fact]
    public async Task ACancelledSevenZipListingThrows()
    {
        var tool = FakeSevenZip("ping -n 120 127.0.0.1 >nul");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ArchiveExtractionService(tool).ListAsync(Archive(), cts.Token).WaitAsync(Limit));
    }

    [Fact]
    public void TheListingGivesTheArchiveAsItsOwnArgumentAfterTheSwitchEnd()
    {
        var info = ArchiveExtractionService.ListStartInfo(@"C:\7z\7z.exe", @"C:\a b\-x.exe");

        Assert.Equal(["l", "--", @"C:\a b\-x.exe"], info.ArgumentList);
        Assert.True(info.RedirectStandardInput);
    }

    // ---- ConfigMgr content copy ------------------------------------------

    [Fact]
    public void ACancelledContentCopyEndsTheChildAndThrows()
    {
        var info = SleepingChild(out var marker);
        using var process = Process.Start(info)!;
        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        Assert.ThrowsAny<OperationCanceledException>(() => CmImportStage.WaitOrTerminate(process, cts.Token));

        Assert.True(process.HasExited);
    }

    [Fact]
    public void AContentCopyThatIsCancelledBeforeItStartsCreatesNothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var destination = Path.Combine(_root, "out", "Content");

        Assert.ThrowsAny<OperationCanceledException>(() => CmImportStage.CopyContent(_root, destination, cts.Token));

        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void TheContentCopyKeepsEachPathAsOneArgument()
    {
        var info = CmImportStage.CopyStartInfo(@"\\site\content$\a b", @"C:\out\Content");

        Assert.Equal([@"\\site\content$\a b", @"C:\out\Content", "/MIR", "/R:2", "/W:2", "/NFL", "/NDL", "/NJH", "/NJS", "/NP"], info.ArgumentList);
    }

    // ---- curl ------------------------------------------------------------

    private static ProcessStartInfo Echo(string text) => new(WindowsPowerShellHost.ExecutableName)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
        ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", $"Write-Output '{text}'" }
    };

    [Fact]
    public async Task AProbeAnswerIsTheStatusAndTheLocation()
    {
        using var process = Process.Start(Echo("302|https://cdn.example.test/a.msi"))!;

        var (status, redirect) = await CurlProcess.ReadProbeAsync(process, default).WaitAsync(Limit);

        Assert.Equal(302, status);
        Assert.Equal("https://cdn.example.test/a.msi", redirect);
    }

    [Fact]
    public async Task ACancelledProbeIsEndedAndThrows()
    {
        var info = SleepingChild(out var marker);
        using var process = Process.Start(info)!;
        var pid = await ReadPidAsync(marker);
        using var cts = new CancellationTokenSource();
        var probing = CurlProcess.ReadProbeAsync(process, cts.Token);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probing.WaitAsync(Limit));
        Assert.False(IsRunning(pid), "the probe is still running after the cancel");
    }

    [Fact]
    public async Task ACancelledReleaseFetchIsEndedAndAFinishedOneReturnsItsText()
    {
        using var finished = Process.Start(Echo("{\"tag_name\":\"v1\"}"))!;
        Assert.Equal("{\"tag_name\":\"v1\"}", (await IconPackService.ReadReleaseAsync(finished, default).WaitAsync(Limit))?.Trim());

        var info = SleepingChild(out var marker);
        using var sleeping = Process.Start(info)!;
        var pid = await ReadPidAsync(marker);
        using var cts = new CancellationTokenSource();
        var fetching = IconPackService.ReadReleaseAsync(sleeping, cts.Token);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetching.WaitAsync(Limit));
        Assert.False(IsRunning(pid), "curl is still running after the cancel");
    }

    // ---- the machine-context runner ---------------------------------------

    [Fact]
    public void TheEngineHasNoPsExecRunner()
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var names = typeof(DefinitionTestRunner).GetMethods(all).Select(m => m.Name).ToList();

        Assert.DoesNotContain(names, n => n.Contains("PsExec", StringComparison.OrdinalIgnoreCase) || n.Contains("AsSystem", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AMachineInstallRunsInTheAccountOfTheCallerAndNamesNoPsExec()
    {
        File.WriteAllText(Path.Combine(_root, "install.bat"), "@echo off\r\necho installed>installed.marker\r\nexit /b 0\r\n");
        var manifest = new StageManifest
        {
            AppName = "Machine test",
            InstallContext = "Machine",
            Detection = new StageDetection { Type = "File", FilePath = _root, FileName = "installed.marker", PropertyType = "Existence" }
        };
        var progress = new List<string>();

        var result = await new DefinitionTestRunner().RunAsync(
            _root, manifest, new AppDefinition { Id = "machine-test", CanUninstall = false }, progress.Add).WaitAsync(Limit);

        Assert.Equal("PASS", result.OverallResult);
        Assert.DoesNotContain(progress, line => line.Contains("psexec", StringComparison.OrdinalIgnoreCase));
    }

    // A descendant that inherited the output pipes and outlives the root process must not hold the caller (review of the pull request).
    private static ProcessStartInfo RootWithLingeringDescendant() => new()
    {
        FileName = System32("cmd.exe"),
        // "start /b" starts ping in the same console and with the same pipes; the root prints and ends at once.
        Arguments = "/c \"start /b ping -n 20 127.0.0.1 > nul & echo root-done\""
    };

    [Fact]
    public async Task ARootThatEndsWhileADescendantHoldsThePipesReturnsAfterTheGraceNotAfterTheDescendant()
    {
        var watch = Stopwatch.StartNew();

        var run = await BoundedProcessRunner.RunAsync(RootWithLingeringDescendant(), TimeSpan.FromMinutes(5)).WaitAsync(Limit);

        Assert.False(run.TimedOut);
        Assert.Equal(0, run.ExitCode);
        Assert.Contains("root-done", run.StdOut);
        Assert.True(watch.Elapsed < BoundedProcessRunner.ReaderGrace + TimeSpan.FromSeconds(4), $"The call took {watch.Elapsed}.");
    }

    [Fact]
    public async Task ACancelWhileADescendantHoldsThePipesEndsTheWaitAtOnce()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => BoundedProcessRunner.RunAsync(RootWithLingeringDescendant(), TimeSpan.FromMinutes(5), cts.Token).WaitAsync(Limit));

        Assert.True(watch.Elapsed < BoundedProcessRunner.ReaderGrace, $"The cancel took {watch.Elapsed}.");
    }
}
