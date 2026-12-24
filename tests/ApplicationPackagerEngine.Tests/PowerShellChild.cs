using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-278: runs a script in a Windows PowerShell 5.1 child for a test, with a time limit, and starts it once more when the child itself crashed.
/// A crash is a Windows exit code (an NTSTATUS value such as 0xC0000409), not the exit code of a script: CLIENT01 recorded powershell.exe ending with
/// 0xC0000409 in ntdll.dll (fast fail code 3, a corrupt list entry; Windows Error Reporting event 1000) during a test run on 2026-12-23, on 2026-12-21 and
/// on 2026-12-19, and a test that expects exit code 1 got -1073740791. A script that crashes twice still fails the test.
/// </summary>
internal static class PowerShellChild
{
    /// <summary>The time limit of one child. A child of these tests ends within seconds; the limit stops a hung child from holding the whole run.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    /// <summary>True when <paramref name="exitCode"/> is a Windows error status (0xC0000000 to 0xCFFFFFFF, such as 0xC0000409 or 0xC0000005). A script ends with a small number; -1 is not one of these.</summary>
    public static bool IsCrash(int exitCode) => unchecked((uint)exitCode) is >= 0xC0000000u and <= 0xCFFFFFFFu;

    public static Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string script, string scriptFilePrefix) =>
        RunAsync(() => WindowsPowerShellHost.RunAsync(script, null, CancellationToken.None, scriptFilePrefix, timeout: Limit));

    /// <summary>Runs <paramref name="start"/>; when the child crashed, runs it one more time and returns that result.</summary>
    internal static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(Func<Task<(int ExitCode, string StdOut, string StdErr)>> start)
    {
        var run = await start();
        return IsCrash(run.ExitCode) ? await start() : run;
    }
}
