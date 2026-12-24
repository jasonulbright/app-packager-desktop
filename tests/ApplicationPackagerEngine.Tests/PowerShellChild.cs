using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-278: runs a script in a Windows PowerShell 5.1 child for a test, with a time limit, and starts it once more when the child itself crashed.
/// A crash is a Windows exit code (an NTSTATUS value such as 0xC0000409), not the exit code of a script: CLIENT01 recorded powershell.exe ending with
/// 0xC0000409 in ntdll.dll (fast fail code 3, a corrupt list entry; Windows Error Reporting event 1000) during a test run on 2026-12-23, on 2026-12-21 and
/// on 2026-12-19, and a test that expects exit code 1 got -1073740791. A script that crashes twice still fails the test.
///
/// A test that starts a Windows PowerShell child through the host of the application uses this helper. A test whose subject is the time limit,
/// the cancellation or the stop of the child calls the host directly and gives it a time limit.
/// </summary>
internal static class PowerShellChild
{
    /// <summary>The time limit of one child. A child of these tests ends within seconds; the limit stops a hung child from holding the whole run.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    /// <summary>The script file prefix of the host, for a call that names none.</summary>
    public const string DefaultPrefix = "ap-mecm";

    /// <summary>True when <paramref name="exitCode"/> is a Windows error status (0xC0000000 to 0xCFFFFFFF, such as 0xC0000409 or 0xC0000005). A script ends with a small number; -1 is not one of these.</summary>
    public static bool IsCrash(int exitCode) => unchecked((uint)exitCode) is >= 0xC0000000u and <= 0xCFFFFFFFu;

    /// <summary>
    /// Runs <paramref name="script"/> in a Windows PowerShell child that has a time limit. A child that outlives the limit is stopped and the call
    /// throws <see cref="TimeoutException"/>. A cancellation of <paramref name="ct"/> stays a cancellation. A child that crashed is started one more
    /// time with the same script, arguments and standard input: <paramref name="onProgress"/> then gets the lines of both children, so a caller that
    /// counts or collects lines uses the other overload and clears its state at each start.
    /// </summary>
    public static Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string script, string scriptFilePrefix = DefaultPrefix, IReadOnlyList<string>? scriptArguments = null, string? standardInput = null,
        Action<string>? onProgress = null, CancellationToken ct = default, TimeSpan? limit = null) =>
        RunAsync(() => WindowsPowerShellHost.RunAsync(script, onProgress, ct, scriptFilePrefix, scriptArguments, standardInput, limit ?? Limit));

    /// <summary>Runs <paramref name="start"/>; when the child crashed, runs it one more time and returns that result.</summary>
    internal static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(Func<Task<(int ExitCode, string StdOut, string StdErr)>> start)
    {
        var run = await start();
        return IsCrash(run.ExitCode) ? await start() : run;
    }
}
