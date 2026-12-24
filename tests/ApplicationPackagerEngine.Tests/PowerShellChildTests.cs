using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>Q-278: the test helper that runs a Windows PowerShell child with a time limit and starts it once more when the child crashed.</summary>
public sealed class PowerShellChildTests
{
    private static Func<Task<(int ExitCode, string StdOut, string StdErr)>> Sequence(List<int> started, params int[] exitCodes) => () =>
    {
        started.Add(exitCodes[Math.Min(started.Count, exitCodes.Length - 1)]);
        return Task.FromResult((started[^1], "out", "err"));
    };

    [Theory]
    [InlineData(-1073740791, true)]  // 0xC0000409, the crash that CLIENT01 recorded
    [InlineData(-1073741819, true)]  // 0xC0000005
    [InlineData(-1073741510, true)]  // 0xC000013A
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(255, false)]
    [InlineData(-1, false)]          // a script can end with -1; it is not a Windows error status
    public void OnlyAWindowsErrorStatusCountsAsACrashOfTheChild(int exitCode, bool crash) => Assert.Equal(crash, PowerShellChild.IsCrash(exitCode));

    [Fact]
    public async Task AChildThatCrashedIsStartedOnceMoreAndTheSecondResultCounts()
    {
        var started = new List<int>();

        var run = await PowerShellChild.RunAsync(Sequence(started, -1073740791, 1));

        Assert.Equal([-1073740791, 1], started);
        Assert.Equal(1, run.ExitCode);
    }

    [Fact]
    public async Task AChildThatCrashesTwiceIsNotStartedAThirdTimeAndTheCrashIsTheResult()
    {
        var started = new List<int>();

        var run = await PowerShellChild.RunAsync(Sequence(started, -1073740791, -1073740791, 0));

        Assert.Equal(2, started.Count);
        Assert.Equal(-1073740791, run.ExitCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AScriptThatEndedWithItsOwnExitCodeIsNotStartedAgain(int exitCode)
    {
        var started = new List<int>();

        var run = await PowerShellChild.RunAsync(Sequence(started, exitCode));

        Assert.Single(started);
        Assert.Equal(exitCode, run.ExitCode);
    }

    [Fact]
    public async Task ARealChildReturnsTheExitCodeOfItsScript()
    {
        var run = await PowerShellChild.RunAsync("Write-Output 'seen'; exit 1", "apd-childtest");

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("seen", run.StdOut.Trim());
    }

    [Fact]
    public async Task ARealChildGetsTheArgumentsAndTheStandardInputAndItsLinesReachTheCallback()
    {
        var lines = new List<string>();

        var run = await PowerShellChild.RunAsync(
            "param([string]$Name)\r\nWrite-Output ('name ' + $Name)\r\nWrite-Output ('input ' + [Console]::In.ReadLine())\r\n[Console]::Error.WriteLine('problem')\r\nexit 5",
            "apd-childtest-args", ["-Name", "a b"], "one line", lines.Add);

        Assert.Equal(5, run.ExitCode);
        Assert.Equal(["name a b", "input one line"], run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        // The callback also holds the lines of a first child that crashed, so only the lines of the last child are compared.
        Assert.Equal(["name a b", "input one line"], lines.TakeLast(2));
        Assert.Contains("problem", run.StdErr);
    }

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "apd-childtest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void Remove(string folder)
    {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task ARealChildThatOutlivesTheLimitIsStoppedAndReportedAndIsNotStartedAgain()
    {
        var folder = NewFolder();
        try
        {
            var starts = Path.Combine(folder, "starts.txt");
            var watch = System.Diagnostics.Stopwatch.StartNew();

            var ex = await Assert.ThrowsAsync<TimeoutException>(() => PowerShellChild.RunAsync(
                $"[System.IO.File]::AppendAllText({PowerShellLiteral.SingleQuoted(starts)}, [string]$PID + [Environment]::NewLine)\r\nStart-Sleep -Seconds 300",
                "apd-childtest-limit", limit: TimeSpan.FromSeconds(8)));

            Assert.Contains("did not finish within 8 seconds and was stopped", ex.Message);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(120), $"The call took {watch.Elapsed}.");
            // A slow computer can reach the limit before the first statement of the script runs: the file then has no line, and no child is left to check.
            var ids = File.Exists(starts) ? File.ReadAllLines(starts) : [];
            Assert.True(ids.Length <= 1, $"The child was started {ids.Length} times.");
            foreach (var id in ids.Select(int.Parse))
            {
                var all = System.Diagnostics.Process.GetProcesses();
                try { Assert.DoesNotContain(all, p => p.Id == id && p.ProcessName.Equals("powershell", StringComparison.OrdinalIgnoreCase)); }
                finally { foreach (var p in all) p.Dispose(); }
            }
        }
        finally { Remove(folder); }
    }

    [Fact]
    public async Task ACancellationOfTheCallerWhileTheChildRunsStaysACancellationAndIsNotATimeLimit()
    {
        var folder = NewFolder();
        using var cts = new CancellationTokenSource();
        try
        {
            var marker = Path.Combine(folder, "started.txt");
            var running = PowerShellChild.RunAsync(
                $"[System.IO.File]::WriteAllText({PowerShellLiteral.SingleQuoted(marker)}, 'started')\r\nStart-Sleep -Seconds 300",
                "apd-childtest-cancel", ct: cts.Token, limit: TimeSpan.FromSeconds(100));
            // The cancel comes only after the script wrote its marker, so it reaches a child that runs and not the start of the call.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!File.Exists(marker) && !running.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(60)) await Task.Delay(100);
            var started = File.Exists(marker);

            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
            Assert.True(started, "The child did not start within 60 seconds.");
        }
        finally
        {
            cts.Cancel();
            Remove(folder);
        }
    }
}
