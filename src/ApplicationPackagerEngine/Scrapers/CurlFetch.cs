using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// One GET with curl.exe that keeps what the scrapers need to name a failure: the body, the response headers, the stderr of curl
/// and the proxy that curl used.
/// </summary>
public static class CurlFetch
{
    /// <param name="Content">The body when curl ended with exit 0 and the body is not blank; otherwise null.</param>
    /// <param name="Failure">The failure text, or null when the answer is a 2xx answer with a body. A non-2xx answer with a body has both.</param>
    /// <param name="ExitCode">The curl exit code; 28 when the bound ended the run.</param>
    /// <param name="Status">The HTTP status of the last response, or null when none arrived.</param>
    public sealed record Result(string? Content, string? Failure, int ExitCode, int? Status);

    /// <summary>
    /// Runs curl with the options, writes the response headers to a temporary file and reads them. A GitHub rate-limit refusal throws
    /// its own message. Other failures come back in <see cref="Result.Failure"/>.
    /// </summary>
    public static async Task<Result> GetAsync(IEnumerable<string> options, string url, TimeSpan bound, CancellationToken ct)
    {
        if (!WinGetReleasePage.AppliesTo(url)) return await SendAsync(options, url, bound, ct);

        // The winget-cli release is also readable from github.com, so a refused or blocked api.github.com does not end the run.
        var (answer, refusal) = await RunAsync(options, url, bound, ct);
        // A proxy can answer a blocked address with a page and status 200.
        if (refusal is null && answer is { Failure: null, Content: { } body } && body.TrimStart() is ['[' or '{', ..]) return answer;

        if (await WinGetReleasePage.ReadAsync(url, ct) is { } release) return new Result(release, null, 0, 200);
        if (refusal is not null) throw new InvalidOperationException($"{refusal} {WinGetReleasePage.NoPathText}");
        var first = answer.Failure ?? "api.github.com gave no release.";
        return new Result(null, $"{first} {WinGetReleasePage.NoPathText}", answer.ExitCode, answer.Status);
    }

    /// <summary>One GET, with no other source for the address.</summary>
    internal static async Task<Result> SendAsync(IEnumerable<string> options, string url, TimeSpan bound, CancellationToken ct)
    {
        var (result, refusal) = await RunAsync(options, url, bound, ct);
        return refusal is null ? result : throw new InvalidOperationException(refusal);
    }

    /// <summary>The most characters of an answer that a scraper holds in memory: 16 Mi characters.</summary>
    public const int MaxAnswerChars = 16 * 1024 * 1024;

    /// <summary>
    /// Reads the answer of curl up to <see cref="MaxAnswerChars"/>. A longer answer ends curl at once and is not returned,
    /// because a page of that size is not a version page and would fill the memory.
    /// </summary>
    private static async Task<(string Text, bool TooLarge)> ReadBoundedAsync(System.Diagnostics.Process process, CancellationToken ct)
    {
        var text = new System.Text.StringBuilder();
        var buffer = new char[8192];
        while (true)
        {
            var read = await process.StandardOutput.ReadAsync(buffer.AsMemory(), ct);
            if (read == 0) return (text.ToString(), false);
            text.Append(buffer, 0, read);
            if (text.Length <= MaxAnswerChars) continue;
            BoundedProcessRunner.Terminate(process);
            return ("", true);
        }
    }

    /// <summary>One curl run, and the text of a GitHub rate-limit refusal when the answer is one.</summary>
    private static async Task<(Result Answer, string? Refusal)> RunAsync(IEnumerable<string> options, string url, TimeSpan bound, CancellationToken ct)
    {
        var headerFile = GitHubRateLimit.NewHeaderFile();
        using var process = await CurlProcess.StartAsync([.. options, .. GitHubRateLimit.HeaderArguments(headerFile)], url, ct);
        var proxy = FetchFailure.ProxyUsed(process.StartInfo.ArgumentList.ToList(), url);

        var stdoutTask = ReadBoundedAsync(process, ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        if (!await RunChildProcesses.WaitOrKillAsync(process, bound, ct))
        {
            var partial = GitHubRateLimit.ReadHeaders(headerFile);
            var timeout = new FetchFailure.Response(url, 28, $"no answer within {(int)bound.TotalSeconds} seconds", partial, null, proxy);
            return (new Result(null, FetchFailure.Describe(timeout), 28, FetchFailure.StatusOf(partial)), null);
        }

        var (stdout, tooLarge) = await stdoutTask;
        var stderr = await stderrTask;
        var headerText = GitHubRateLimit.ReadHeaders(headerFile);
        if (tooLarge)
        {
            var oversize = new FetchFailure.Response(url, 63, $"the answer is larger than {MaxAnswerChars / (1024 * 1024)} MiB", headerText, null, proxy);
            return (new Result(null, FetchFailure.Describe(oversize), 63, FetchFailure.StatusOf(headerText)), null);
        }
        var refused = GitHubRateLimit.Refusal(url, headerText, stdout);
        var response = new FetchFailure.Response(url, process.ExitCode, stderr, headerText, stdout, proxy);
        var content = process.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout) ? stdout : null;
        return (new Result(content, FetchFailure.FailureOf(response), process.ExitCode, FetchFailure.StatusOf(headerText)), refused);
    }
}
