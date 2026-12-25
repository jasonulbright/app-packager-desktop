using System.Diagnostics;
using System.Text;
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

    /// <summary>
    /// Q-283: starts the program of <paramref name="startInfo"/> (a test that builds its own command line for powershell.exe) through <see cref="BoundedChild"/>, so
    /// the child has a time limit, and starts it once more when the child crashed. The script of such a test must give the same result when it runs a second time.
    /// A script that can write files before it crashes passes <paramref name="startAgain"/>: the child then starts again only when that returns true
    /// (for example: the script wrote no result file), so a script that did its work is never run twice.
    /// </summary>
    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(
        ProcessStartInfo startInfo, TimeSpan? limit = null, CancellationToken ct = default, Func<bool>? startAgain = null)
    {
        var run = await BoundedChild.RunAsync(startInfo, limit, ct).ConfigureAwait(false);
        return IsCrash(run.ExitCode) && (startAgain is null || startAgain()) ? await BoundedChild.RunAsync(startInfo, limit, ct).ConfigureAwait(false) : run;
    }

    /// <summary>The form of <see cref="RunProcessAsync"/> for a test method that is not asynchronous.</summary>
    public static (int ExitCode, string StdOut, string StdErr) RunProcess(ProcessStartInfo startInfo, TimeSpan? limit = null, Func<bool>? startAgain = null) =>
        // The call runs on a pool thread: a continuation never waits for the thread of the test, which is blocked here.
        Task.Run(() => RunProcessAsync(startInfo, limit, startAgain: startAgain)).GetAwaiter().GetResult();

    /// <summary>
    /// Q-278: starts a child that a test works with while it runs (the child holds a lock, or owns other processes), and waits until
    /// <paramref name="ready"/> is true, the child ends or <paramref name="limit"/> passes. A child that crashed before it was ready is started one
    /// more time, with a new wait. The caller asserts the ready state itself, ends the child and disposes it: a child that is not ready is returned too.
    /// A child that can leave a file before it crashes passes <paramref name="startAgain"/>, which removes that file and returns true, or returns
    /// false when a second start cannot give a true result. A <paramref name="ready"/> that throws ends the child, and the error goes to the caller.
    /// </summary>
    public static async Task<Process> StartUntilReadyAsync(ProcessStartInfo startInfo, Func<bool> ready, TimeSpan limit, Func<bool>? startAgain = null)
    {
        var process = Process.Start(startInfo)!;
        try
        {
            for (var first = true; ; first = false)
            {
                var watch = Stopwatch.StartNew();
                while (!ready() && !process.HasExited && watch.Elapsed < limit) await Task.Delay(50).ConfigureAwait(false);
                // The ready state is read once more, and only after the end of the child is seen: a child can write its signal and end between
                // two looks, and a child that ended wrote all it writes.
                if (!first || !process.HasExited || !IsCrash(process.ExitCode) || ready() || (startAgain is not null && !startAgain())) return process;
                process.Dispose();
                process = Process.Start(startInfo)!;
            }
        }
        catch
        {
            // The caller has no process to end yet. The wait is necessary: the stop of a process is not complete when Kill returns.
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                process.WaitForExit(10_000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
            process.Dispose();
            throw;
        }
    }

    /// <summary>The form of <see cref="StartUntilReadyAsync"/> for a test method that is not asynchronous.</summary>
    public static Process StartUntilReady(ProcessStartInfo startInfo, Func<bool> ready, TimeSpan limit, Func<bool>? startAgain = null) =>
        Task.Run(() => StartUntilReadyAsync(startInfo, ready, limit, startAgain)).GetAwaiter().GetResult();

    /// <summary>Runs <paramref name="start"/>; when the child crashed, runs it one more time and returns that result.</summary>
    internal static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(Func<Task<(int ExitCode, string StdOut, string StdErr)>> start)
    {
        var run = await start();
        return IsCrash(run.ExitCode) ? await start() : run;
    }
}

/// <summary>
/// Q-283: runs one child process for a test with a time limit. Both output streams are read while the child runs, so a full pipe never holds the child,
/// and no read is done before the limit applies: a test that reads a stream to its end and then waits has no limit at all, because the read waits for
/// a child that hangs. A child that outlives the limit is stopped with everything it started and the call throws <see cref="TimeoutException"/> with
/// the text the child wrote. A cancellation of the caller stops the child too and stays a cancellation.
///
/// The helper does not use the runner of the application: that runner adds the child to the list of children of a run, and tests read that list.
/// </summary>
internal static class BoundedChild
{
    /// <summary>How long the readers get after the child ended: a process that the child started can hold the pipes open.</summary>
    private static readonly TimeSpan ReaderGrace = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Starts <paramref name="startInfo"/> with redirected output and no window, and returns the exit code and the two texts. A standard input that the
    /// caller redirected is closed at once, so a child that reads it gets the end of the input. The limit is <see cref="PowerShellChild.Limit"/> when none is given.
    /// </summary>
    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(ProcessStartInfo startInfo, TimeSpan? limit = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var time = limit ?? PowerShellChild.Limit;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        // The readers never take the token: a read that is left alone leaves the child blocked on a full pipe. The end of the child ends them.
        var readers = Task.WhenAll(DrainAsync(process.StandardOutput, stdout), DrainAsync(process.StandardError, stderr));
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bounded.CancelAfter(time);
        try
        {
            if (startInfo.RedirectStandardInput) process.StandardInput.Close();
            await process.WaitForExitAsync(bounded.Token).ConfigureAwait(false);
            await WaitForReadersAsync(readers, bounded.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Stop(process);
            await WaitForReadersAsync(readers, CancellationToken.None).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException(
                $"The child process ({Path.GetFileName(startInfo.FileName)}) did not finish within {(int)time.TotalSeconds} seconds and was stopped. Output: {Text(stdout)} Errors: {Text(stderr)}");
        }
        return (process.ExitCode, Text(stdout), Text(stderr));
    }

    /// <summary>The form of <see cref="RunAsync"/> for a test method that is not asynchronous.</summary>
    public static (int ExitCode, string StdOut, string StdErr) Run(ProcessStartInfo startInfo, TimeSpan? limit = null) =>
        // The call runs on a pool thread: a continuation never waits for the thread of the test, which is blocked here.
        Task.Run(() => RunAsync(startInfo, limit)).GetAwaiter().GetResult();

    /// <summary>Makes a directory junction with mklink (it needs no elevation) and stops a cmd.exe that does not return.</summary>
    public static void Junction(string link, string target)
    {
        // cmd.exe reads the command line itself: each path stands in quotes, so a character such as & in a path does not end the command.
        Run(new ProcessStartInfo(SystemPrograms.Cmd, $"/c mklink /J \"{link}\" \"{target}\""), TimeSpan.FromSeconds(30));
    }

    private static string Text(StringBuilder text)
    {
        lock (text) return text.ToString();
    }

    private static async Task DrainAsync(StreamReader reader, StringBuilder into)
    {
        var buffer = new char[4096];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false)) > 0)
                lock (into) into.Append(buffer, 0, read);
        }
        // A pipe that breaks when the child is stopped ends the read; the text so far stays.
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    /// <summary>Waits until both readers end or the grace passes; the text so far stays. A cancelled token throws.</summary>
    private static async Task WaitForReadersAsync(Task readers, CancellationToken ct)
    {
        try { await readers.WaitAsync(ReaderGrace, ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
    }

    /// <summary>Ends the child and what it started, and waits for the end. A handle that is only disposed leaves the child running.</summary>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        try { process.WaitForExit(10_000); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
