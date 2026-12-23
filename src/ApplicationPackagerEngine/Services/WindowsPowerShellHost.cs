using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Runs a script in a Windows PowerShell 5.1 child process (powershell.exe).
/// .NET Framework modules and assemblies (the ConfigMgr module, the WSUS
/// administration API) do not load in a .NET 10 process, so every call into
/// them goes through this host.
/// </summary>
public static class WindowsPowerShellHost
{
    /// <summary>
    /// The full path of Windows PowerShell 5.1. A start by bare name searches the application folder and the
    /// current folder before System32, so a planted powershell.exe would run in its place.
    /// </summary>
    public static readonly string ExecutableName = SystemPrograms.WindowsPowerShell;

    /// <summary>
    /// Sets the console output code page to UTF-8 on line 1, together with the script body, so error line numbers
    /// stay the same. A redirected Windows PowerShell writes in the OEM code page unless the console encoding is set.
    /// </summary>
    internal const string Utf8OutputPrefix = "[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false); ";

    /// <summary>The blanks and comments before the first statement. The group is atomic, so a word inside a comment is never taken for a statement.</summary>
    private const string Lead = @"\A(?>(?:\uFEFF|\s|#[^\r\n]*|<#.*?#>)*)";

    private const RegexOptions ScanOptions = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant;

    private static readonly TimeSpan ScanLimit = TimeSpan.FromSeconds(2);

    /// <summary>A script that starts with an attribute, a param block or a using statement: a statement before it ends the block.</summary>
    private static readonly Regex StartsWithBlock = new(Lead + @"(?:\[|param\b|using\b)", ScanOptions, ScanLimit);

    /// <summary>A script that starts with a named block. A statement before such a block turns the block into a command.</summary>
    private static readonly Regex StartsWithNamedBlock = new(Lead + @"(?:begin|process|end|dynamicparam)\b", ScanOptions, ScanLimit);

    /// <summary>The text after a param block starts with a named block.</summary>
    private static readonly Regex StartsWithNamedBlockAfterParam = new(Lead + @"(?:begin|process|end|dynamicparam)\b", ScanOptions, ScanLimit);

    /// <summary>
    /// A param block with no nested parenthesis, quote or comment: the statement can follow it on the same line. Every quote character of PowerShell
    /// counts, the typographic single and double quotes too (U+2018 to U+201B, U+201C to U+201E), because a default value in them can hold a parenthesis.
    /// </summary>
    private static readonly Regex SimpleParamBlock = new(Lead + @"param\s*\([^()'""`#<\u2018-\u201E]*\)", ScanOptions, ScanLimit);

    /// <summary>
    /// Puts <see cref="Utf8OutputPrefix"/> in front of <paramref name="script"/>, or after its simple param block. A script with
    /// another start (an attribute, a param block with a nested parenthesis, a using statement) is left as it is, because a
    /// statement before them ends the block; <paramref name="applied"/> is then false, and the caller keeps the OEM decoding
    /// that matches the child.
    /// </summary>
    public static string WithUtf8Output(string script, out bool applied)
    {
        applied = true;
        try
        {
            // A statement in front of a named block (begin, process, end, dynamicparam) makes the block a command that does not run.
            if (StartsWithNamedBlock.IsMatch(script)) { applied = false; return script; }
            if (!StartsWithBlock.IsMatch(script)) return Utf8OutputPrefix + script;
            var param = SimpleParamBlock.Match(script);
            if (param.Success)
            {
                var rest = script[(param.Index + param.Length)..];
                if (!StartsWithNamedBlockAfterParam.IsMatch(rest))
                    return script[..(param.Index + param.Length)] + "; " + Utf8OutputPrefix + rest;
            }
        }
        catch (RegexMatchTimeoutException) { }
        applied = false;
        return script;
    }

    /// <summary>
    /// Writes <paramref name="script"/> to a temporary .ps1, runs it with
    /// -NoProfile -ExecutionPolicy Bypass -File, streams each standard output
    /// line to <paramref name="onProgress"/>, and returns the exit code, the
    /// joined output and the standard error text. Arguments go after the
    /// script path, one quoted argument each. With
    /// <paramref name="standardInput"/> set, the text is written to the
    /// child's standard input as UTF-8, which is then closed; the script reads
    /// it back as UTF-8 (see <see cref="StandardInputEncoding"/>). Both output
    /// streams are read at the same time, so a child that fills one pipe
    /// while the other is being read still completes. Cancellation ends the
    /// child's process tree and waits for it before the script file is removed.
    /// </summary>
    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string script, Action<string>? onProgress, CancellationToken ct,
        string scriptFilePrefix = "ap-mecm",
        IReadOnlyList<string>? scriptArguments = null,
        string? standardInput = null,
        TimeSpan? timeout = null)
    {
        // The timeout is the child's time limit. The caller's own cancellation stays a cancellation.
        using var timeoutSource = timeout is { } limit ? new CancellationTokenSource(limit) : null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutSource?.Token ?? CancellationToken.None);
        var runToken = linked.Token;

        // A script file keeps the script text out of command-line quoting.
        var scriptPath = Path.Combine(Path.GetTempPath(), $"{scriptFilePrefix}-{Guid.NewGuid():N}.ps1");
        var text = WithUtf8Output(script, out var utf8Output);
        await File.WriteAllTextAsync(scriptPath, text, Encoding.UTF8, ct);

        try
        {
            using var process = new Process();
            // Standard input is always redirected: a child that reads it gets end of input and never waits for a console.
            process.StartInfo = BuildStartInfo(scriptPath, scriptArguments, redirectStandardInput: true, utf8Output);

            process.Start();
            // The window-close stop ends this child, so a publish does not continue after the window is gone.
            RunChildProcesses.Track(process);

            // Neither reader takes the caller's token: an abandoned read leaves the child
            // blocked on a full pipe, and terminating the child is what ends both streams.
            var outLines = new List<string>();
            async Task ReadOutputAsync()
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync(CancellationToken.None)) is not null)
                {
                    outLines.Add(line);
                    // A callback that throws must not stop the reader: the child would fill the pipe and never end.
                    try { onProgress?.Invoke(line); }
                    catch (Exception) { Trace.WriteLine("A progress callback of the Windows PowerShell host failed."); }
                }
            }
            var stdoutTask = ReadOutputAsync();
            var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

            try
            {
                // A script that never reads its input can exit first and close the pipe.
                try
                {
                    if (standardInput is not null) await process.StandardInput.WriteLineAsync(standardInput.AsMemory(), runToken);
                    process.StandardInput.Close();
                }
                catch (IOException)
                {
                    try { process.StandardInput.Dispose(); } catch (IOException) { }
                }
                await process.WaitForExitAsync(runToken);
            }
            catch (OperationCanceledException)
            {
                BoundedProcessRunner.Terminate(process);
                try { await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None); }
                catch (Exception) { }
                if (timeoutSource is { IsCancellationRequested: true } && !ct.IsCancellationRequested)
                    throw new TimeoutException(
                        $"The Windows PowerShell child ({scriptFilePrefix}) did not finish within {(int)timeout!.Value.TotalSeconds} seconds and was stopped.");
                throw;
            }

            await stdoutTask;
            var stderr = await stderrTask;
            return (process.ExitCode, string.Join(Environment.NewLine, outLines), stderr);
        }
        finally
        {
            try { File.Delete(scriptPath); } catch { }
        }
    }

    /// <summary>
    /// The encoding of the child's standard input. The script reads it with a UTF-8
    /// reader over the raw standard input stream, because the console input code
    /// page of a hidden console is the OEM page and decodes non-ASCII text differently.
    /// </summary>
    public static readonly Encoding StandardInputEncoding = new UTF8Encoding(false);

    private static readonly Encoding Utf8Output = new UTF8Encoding(false);

    /// <summary>
    /// The process start settings for one script run. Public so the argument
    /// and environment construction is assertable without starting a process.
    /// </summary>
    public static ProcessStartInfo BuildStartInfo(
        string scriptPath, IReadOnlyList<string>? scriptArguments = null, bool redirectStandardInput = false, bool utf8Output = false)
    {
        // -NonInteractive: a cmdlet that would prompt fails at once instead of waiting on a hidden console.
        var arguments = new StringBuilder($"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"");
        foreach (var argument in scriptArguments ?? [])
            arguments.Append(' ').Append(QuoteArgument(argument));

        var startInfo = new ProcessStartInfo
        {
            FileName = ExecutableName,
            Arguments = arguments.ToString(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectStandardInput,
            StandardInputEncoding = redirectStandardInput ? StandardInputEncoding : null,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (utf8Output)
        {
            startInfo.StandardOutputEncoding = Utf8Output;
            startInfo.StandardErrorEncoding = Utf8Output;
        }
        ApplyLogonModulePath(startInfo);
        return startInfo;
    }

    /// <summary>
    /// Gives a Windows PowerShell child the module path a logon session starts
    /// with. A PSModulePath inherited from PowerShell 7 makes Windows PowerShell
    /// load 7.x modules: the security module then lacks
    /// Get-AuthenticodeSignature and the utility module lacks Get-FileHash. The
    /// machine value carries the Configuration Manager console's module folder.
    /// </summary>
    public static void ApplyLogonModulePath(ProcessStartInfo startInfo)
    {
        var modulePath = LogonModulePath(
            Environment.GetEnvironmentVariable("PSModulePath", EnvironmentVariableTarget.User),
            Environment.GetEnvironmentVariable("PSModulePath", EnvironmentVariableTarget.Machine));
        if (modulePath.Length > 0) startInfo.Environment["PSModulePath"] = modulePath;
        else startInfo.Environment.Remove("PSModulePath");
    }

    /// <summary>The user value, then the machine value, joined; an empty value is left out.</summary>
    public static string LogonModulePath(string? userValue, string? machineValue) =>
        string.Join(";", new[] { userValue, machineValue }.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>
    /// Quotes one argument the way the Windows command-line parser reads it
    /// back: backslashes before a quote are doubled and the quote escaped.
    /// </summary>
    public static string QuoteArgument(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0) return argument;
        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
                backslashes = 0;
                continue;
            }
            sb.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}
