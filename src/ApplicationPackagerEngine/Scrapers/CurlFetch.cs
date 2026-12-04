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
        var headerFile = GitHubRateLimit.NewHeaderFile();
        using var process = CurlProcess.Start([.. options, .. GitHubRateLimit.HeaderArguments(headerFile)], url);
        var proxy = FetchFailure.ProxyUsed(process.StartInfo.ArgumentList.ToList(), url);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        if (!await RunChildProcesses.WaitOrKillAsync(process, bound, ct))
        {
            var partial = GitHubRateLimit.ReadHeaders(headerFile);
            var timeout = new FetchFailure.Response(url, 28, $"no answer within {(int)bound.TotalSeconds} seconds", partial, null, proxy);
            return new Result(null, FetchFailure.Describe(timeout), 28, FetchFailure.StatusOf(partial));
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        var headerText = GitHubRateLimit.ReadHeaders(headerFile);
        GitHubRateLimit.ThrowIfRefusedText(url, headerText, stdout);
        var response = new FetchFailure.Response(url, process.ExitCode, stderr, headerText, stdout, proxy);
        var content = process.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout) ? stdout : null;
        return new Result(content, FetchFailure.FailureOf(response), process.ExitCode, FetchFailure.StatusOf(headerText));
    }
}
