using System.Diagnostics;

namespace ApplicationPackagerEngine.Services;

/// <summary>What one bounded child process produced.</summary>
public sealed record ProcessRunResult(int ExitCode, string StdOut, string StdErr, bool TimedOut);

/// <summary>
/// Runs a child process with both output streams drained and its lifetime bounded.
///
/// Reading one stream to completion while the other fills its buffer deadlocks, and an
/// unbounded wait on a hung child hangs the caller with it. A run that overruns its own
/// timeout is that run failing; only the caller's own cancellation propagates, so a
/// timeout is never mistaken for the operator stopping a batch.
///
/// The captured text is unbounded by default. A caller that needs only the exit code, or the start of the text,
/// passes a limit: the rest is read and dropped, so the child never blocks on a full pipe and memory does not grow with its output.
/// </summary>
public static class BoundedProcessRunner
{
    /// <param name="startInfo">The program to start; its streams are redirected here.</param>
    /// <param name="timeout">The longest run before the process and its tree end.</param>
    /// <param name="ct">The caller's cancellation.</param>
    /// <param name="maxCapturedChars">The most characters kept from each stream; null keeps all of it.</param>
    public static async Task<ProcessRunResult> RunAsync(
        ProcessStartInfo startInfo, TimeSpan timeout, CancellationToken ct = default, int? maxCapturedChars = null)
    {
        ct.ThrowIfCancellationRequested();

        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        RunChildProcesses.Track(process);
        // A redirected standard input is closed at once, so a child that reads it gets end of input instead of waiting.
        if (startInfo.RedirectStandardInput) process.StandardInput.Close();

        // Drained together and never through the caller's token: an abandoned read leaves the child blocked on a full pipe.
        // The text goes to a buffer as it arrives, so the part that came before a stop is not lost.
        var stdout = new System.Text.StringBuilder();
        var stderr = new System.Text.StringBuilder();
        var stdoutTask = DrainAsync(process.StandardOutput, stdout, maxCapturedChars);
        var stderrTask = DrainAsync(process.StandardError, stderr, maxCapturedChars);

        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bounded.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(bounded.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Terminate(process);
            // The end of the tree closes the pipes. A descendant that left the tree may still hold them, so this wait has a limit too.
            await WaitForReadersAsync(stdoutTask, stderrTask, ReaderGrace, CancellationToken.None).ConfigureAwait(false);
            // The caller's cancellation is the operator; the timeout is this run's own
            // failure and must not read as an interrupted batch.
            ct.ThrowIfCancellationRequested();
            return new ProcessRunResult(-1, Text(stdout), Text(stderr), TimedOut: true);
        }

        // The root has ended. A descendant that inherited the pipes keeps them open, so the readers get a limited time, and a cancel of the caller ends the wait.
        await WaitForReadersAsync(stdoutTask, stderrTask, ReaderGrace, ct).ConfigureAwait(false);
        return new ProcessRunResult(process.ExitCode, Text(stdout), Text(stderr), TimedOut: false);
    }

    /// <summary>How long the output readers get after the root process has ended: a descendant that holds the pipes does not hold the caller.</summary>
    internal static readonly TimeSpan ReaderGrace = TimeSpan.FromSeconds(5);

    private static string Text(System.Text.StringBuilder text)
    {
        lock (text) return text.ToString();
    }

    private static async Task DrainAsync(StreamReader reader, System.Text.StringBuilder into, int? maxChars)
    {
        var buffer = new char[4096];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false)) > 0)
            {
                lock (into)
                {
                    var room = maxChars is { } limit ? Math.Max(0, limit - into.Length) : read;
                    if (room > 0) into.Append(buffer, 0, Math.Min(read, room));
                }
            }
        }
        catch (Exception) { }
    }

    /// <summary>Waits until both readers end, the grace passes (the text so far stays) or the token is cancelled (which throws).</summary>
    private static async Task WaitForReadersAsync(Task stdoutTask, Task stderrTask, TimeSpan grace, CancellationToken ct)
    {
        try { await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(grace, ct).ConfigureAwait(false); }
        catch (TimeoutException) { }
    }

    /// <summary>
    /// Ends only this process and whatever it started, then waits for it to go. Disposing
    /// a Process handle does not stop the child, so a caller that merely walks away leaves
    /// it running and still writing.
    /// </summary>
    public static void Terminate(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception) { }
        try { process.WaitForExit(10_000); } catch (Exception) { }
    }
}
