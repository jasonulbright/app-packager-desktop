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
}
