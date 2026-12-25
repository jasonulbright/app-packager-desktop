using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.VendorImport;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Scrapes a web page via HTTP GET with curl.exe and extracts a version string
/// using a regex pattern. Pattern LAST_MODIFIED reads the Last-Modified header as
/// a date version; a REDIR: prefix matches against the final redirect URL instead
/// of the page body, or against the target of a meta refresh element when the page
/// at the requested address carries one and no HTTP redirect.
/// </summary>
public class HttpRegexScraper : IVersionScraper
{
    public virtual string Type => "HttpRegex";

    public virtual async Task<string?> GetLatestVersionAsync(VersionScraperConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Url) || string.IsNullOrWhiteSpace(config.Pattern))
            return null;

        var (version, _) = await FetchVersionAndUrlAsync(config, ct);
        return version;
    }

    /// <summary>
    /// Fetches content and extracts both version (Pattern) and optional download URL (DownloadUrlQuery)
    /// in a single request.
    /// </summary>
    public virtual async Task<(string? Version, string? DownloadUrl)> GetVersionAndDownloadUrlAsync(
        VersionScraperConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Url) || string.IsNullOrWhiteSpace(config.Pattern))
            return (null, null);

        return await FetchVersionAndUrlAsync(config, ct);
    }

    private async Task<(string? Version, string? DownloadUrl)> FetchVersionAndUrlAsync(
        VersionScraperConfig config, CancellationToken ct)
    {
        if (config.Pattern.Equals("LAST_MODIFIED", StringComparison.OrdinalIgnoreCase))
        {
            var dateVersion = await FetchLastModifiedVersionAsync(config.Url, ct);
            return (dateVersion, null);
        }

        var isRedirectMode = config.Pattern.StartsWith("REDIR:");
        var pattern = isRedirectMode ? config.Pattern["REDIR:".Length..] : config.Pattern;

        var ua = config.NoUserAgent ? null : UserAgent;
        var headers = CurlHeaders.Arguments(config.RequestHeaders);
        string? content;
        string? failure = null;
        if (isRedirectMode)
        {
            content = await FetchRedirectUrlAsync(config.Url, ct, ua, headers);
            // A site can answer 200 with a page that sends the browser on instead of an HTTP redirect. The page is read only when
            // no HTTP redirect left the requested address: any other final address can be the installer, which is not a page.
            if (content is not null && SameAddress(content, config.Url) && !VendorLimits.Match(content, pattern, RegexOptions.Multiline).Success)
            {
                var page = await FetchAsync(config.Url, ct, ua, headers, config.FetchRetries, config.FetchMaxTimeSeconds);
                if (page.Content is not null && MetaRefreshTarget(page.Content, config.Url) is { } target) content = target;
            }
        }
        else
        {
            // releases/latest names the one release that GitHub chose; the list lets the highest published version that carries the asset win.
            var listUrl = GitHubReleases.ListUrlFor(config.Url);
            var fetched = await FetchAsync(listUrl ?? config.Url, ct, ua, headers, config.FetchRetries, config.FetchMaxTimeSeconds);
            // The error answer of the GitHub API is JSON that no version pattern reads, so every non-2xx answer of it is a failure.
            if (fetched.Failure is not null && (fetched.ExitCode != 0 || GitHubReleases.IsApi(config.Url))) throw new FetchFailedException(fetched.Failure);
            content = fetched.Content;
            failure = fetched.Failure;
            if (content is not null && listUrl is not null)
                content = GitHubReleases.ChooseText(content, config.Url, GitHubReleases.PatternVersion(pattern, config.SelectHighestVersion));
        }
        if (content is null)
        {
            if (failure is not null) throw new FetchFailedException(failure);
            return (null, null);
        }

        var version = string.IsNullOrWhiteSpace(config.ServedUrlTemplate) || isRedirectMode
            ? ExtractVersion(content, pattern, config.SelectHighestVersion)
            : await NewestServedVersionAsync(content, pattern, config.ServedUrlTemplate, ct, ua, headers);
        // A page that answered with an error status and holds no version: the status is the reason.
        if (version is null && failure is not null) throw new FetchFailedException(failure);
        if (version is null && !string.IsNullOrWhiteSpace(config.NotFoundMessage)) throw new FetchFailedException(config.NotFoundMessage);

        string? downloadUrl = null;
        if (!string.IsNullOrEmpty(config.DownloadUrlQuery))
        {
            // {version} lets the URL pattern target the same release the version came from,
            // which matters when max-by-version selection picks a later match.
            var urlPattern = version is not null
                ? config.DownloadUrlQuery.Replace("{version}", Regex.Escape(version))
                : config.DownloadUrlQuery;
            var urlMatch = VendorLimits.Match(content, urlPattern, RegexOptions.Multiline);
            if (urlMatch.Success && urlMatch.Groups.Count > 1)
                downloadUrl = urlMatch.Groups[1].Value;
        }

        return (version, downloadUrl);
    }

    /// <summary>
    /// Extracts the version capture from content. With selectHighest, every match is
    /// collected and the highest by version comparison wins; otherwise the first match does.
    /// </summary>
    public static string? ExtractVersion(string content, string pattern, bool selectHighest)
    {
        var matches = VendorLimits.Matches(content, pattern, RegexOptions.Multiline);
        if (matches.Count == 0) return null;

        if (!selectHighest)
        {
            var first = matches[0];
            return first.Groups.Count > 1 ? first.Groups[1].Value : null;
        }

        var candidates = matches
            .Where(m => m.Groups.Count > 1)
            .Select(m => m.Groups[1].Value)
            .ToList();

        return candidates.Count == 0 ? null : LooseVersion.SelectHighest(candidates);
    }

    /// <summary>
    /// True when the output of the redirect request names the requested address; path and query compare with case. curl writes the first byte of a body without a
    /// stated length before the address, so the output is also read without its first character.
    /// </summary>
    internal static bool SameAddress(string output, string requested)
    {
        if (!Uri.TryCreate(requested.Trim(), UriKind.Absolute, out var wanted)) return false;
        var text = output.Trim();
        foreach (var candidate in new[] { text, text.Length > 1 ? text[1..] : text })
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var found)
                && Uri.Compare(found, wanted, UriComponents.HttpRequestUrl, UriFormat.SafeUnescaped, StringComparison.Ordinal) == 0) return true;
        return false;
    }

    /// <summary>
    /// The address that a page sends the browser to with a meta refresh element, resolved against <paramref name="pageUrl"/>;
    /// null when the page has none.
    /// </summary>
    public static string? MetaRefreshTarget(string html, string pageUrl)
    {
        foreach (var tag in VendorLimits.Matches(html, @"<meta\b[^>]*>", RegexOptions.IgnoreCase))
        {
            if (!VendorLimits.Match(tag.Value, @"\bhttp-equiv\s*=\s*[""']?refresh\b", RegexOptions.IgnoreCase).Success) continue;
            var target = VendorLimits.Match(tag.Value, @"\bcontent\s*=\s*[""']\s*[\d.]*\s*[;,]\s*url\s*=\s*['""]?(?<url>[^""'>\s]+)", RegexOptions.IgnoreCase);
            if (!target.Success) continue;
            return ChainedHttpRegexScraper.ResolveUrl(pageUrl, System.Net.WebUtility.HtmlDecode(target.Groups["url"].Value));
        }
        return null;
    }

    /// <summary>-A and the agent, or nothing when no agent is sent.</summary>
    protected static string[] UserAgentArguments(string? userAgent) => userAgent is null ? [] : ["-A", userAgent];

    protected const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";

    /// <summary>
    /// Fetches the final redirect URL without downloading content.
    /// Uses curl -w to extract the effective URL after all redirects.
    /// </summary>
    private static async Task<string?> FetchRedirectUrlAsync(string url, CancellationToken ct, string? userAgent = null, IReadOnlyList<string>? headers = null)
    {
        using var process = await CurlProcess.StartAsync(
            ["-L", "--silent", "--max-time", "60", "--max-redirs", "10", "--max-filesize", "1", "-w", "%{url_effective}", .. UserAgentArguments(userAgent), .. headers ?? []], url, ct);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        if (!await RunChildProcesses.WaitOrKillAsync(process, TimeSpan.FromSeconds(65), ct))
        {
            return null;
        }

        var stdout = await stdoutTask;
        // Exit 63 is --max-filesize exceeded, which is expected: only the effective URL is read.
        return (process.ExitCode == 0 || process.ExitCode == 63) && !string.IsNullOrWhiteSpace(stdout) ? stdout : null;
    }

    private const int DefaultFetchMaxTimeSeconds = 25;
    private const int FetchRetryDelaySeconds = 5;

    /// <summary>
    /// The curl switches that bound one page fetch: the time limit of an attempt, and
    /// with retries the retry count and the pause between attempts. curl repeats only a
    /// timeout or a 5xx answer.
    /// </summary>
    public static IReadOnlyList<string> FetchLimitArguments(int retries, int maxTimeSeconds)
    {
        var arguments = new List<string> { "--max-time", (maxTimeSeconds > 0 ? maxTimeSeconds : DefaultFetchMaxTimeSeconds).ToString() };
        if (retries > 0)
            arguments.AddRange(["--retry", retries.ToString(), "--retry-delay", FetchRetryDelaySeconds.ToString()]);
        return arguments;
    }

    /// <summary>The time after which a page fetch with these limits is stopped: every attempt, every pause, and five seconds of margin.</summary>
    public static TimeSpan FetchBound(int retries, int maxTimeSeconds)
    {
        var attempt = maxTimeSeconds > 0 ? maxTimeSeconds : DefaultFetchMaxTimeSeconds;
        var count = Math.Max(retries, 0);
        return TimeSpan.FromSeconds(attempt * (count + 1) + FetchRetryDelaySeconds * count + 5);
    }

    /// <summary>
    /// The highest Pattern match whose installer URL answers. Throws when no listed
    /// version is served: an older staged version must not be read as the latest.
    /// </summary>
    private static async Task<string?> NewestServedVersionAsync(string content, string pattern, string urlTemplate,
        CancellationToken ct, string? userAgent, IReadOnlyList<string> headers)
    {
        var candidates = VendorLimits.Matches(content, pattern, RegexOptions.Multiline)
            .Where(m => m.Groups.Count > 1)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Where(c => !ImportedRunScope.Active || Services.VendorImport.CapturedValueRules.IsShortVersion(c))
            .ToList();
        if (candidates.Count == 0) return null;

        while (candidates.Count > 0)
        {
            var candidate = LooseVersion.SelectHighest(candidates);
            if (candidate is null) break;
            candidates.Remove(candidate);
            var status = await ServedStatusAsync(urlTemplate.Replace("{version}", candidate, StringComparison.OrdinalIgnoreCase), ct, userAgent, headers);
            if (status is "200" or "206") return candidate;
        }
        throw new InvalidOperationException($"No listed version has a downloadable installer at {urlTemplate}.");
    }

    /// <summary>The HTTP status of a one-byte range request, or the empty string when curl gets no answer.</summary>
    private static async Task<string> ServedStatusAsync(string url, CancellationToken ct, string? userAgent, IReadOnlyList<string> headers)
    {
        var sink = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        using var process = await CurlProcess.StartAsync(
            ["-L", "--silent", "--range", "0-0", "--output", sink, "--write-out", "%{http_code}", "--max-time", "60",
             .. UserAgentArguments(userAgent), .. headers], url, ct);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        if (!await RunChildProcesses.WaitOrKillAsync(process, TimeSpan.FromSeconds(65), ct))
        {
            ct.ThrowIfCancellationRequested();
            return "";
        }
        return (await stdoutTask).Trim();
    }

    /// <param name="nameFailure">A fetch that curl ends with an error throws and names the curl exit code; otherwise it returns null.</param>
    protected static async Task<string?> FetchViaIwrAsync(string url, CancellationToken ct, string? userAgent = null, IReadOnlyList<string>? headers = null,
        int retries = 0, int maxTimeSeconds = 0, bool nameFailure = false)
    {
        var result = await FetchAsync(url, ct, userAgent, headers, retries, maxTimeSeconds);
        if (result.ExitCode != 0 && nameFailure && result.Failure is not null) throw new FetchFailedException(result.Failure);
        return result.Content;
    }

    /// <summary>One page fetch for a scraper that must tell the failures apart.</summary>
    protected static Task<CurlFetch.Result> FetchPageAsync(string url, CancellationToken ct, string? userAgent, IReadOnlyList<string> headers) =>
        FetchAsync(url, ct, userAgent, headers, 0, 0);

    /// <summary>One page fetch that keeps the status, the curl exit code and the failure text. curl.exe follows a 308 redirect, which Invoke-WebRequest under Windows PowerShell 5.1 does not.</summary>
    private static Task<CurlFetch.Result> FetchAsync(string url, CancellationToken ct, string? userAgent, IReadOnlyList<string>? headers, int retries, int maxTimeSeconds) =>
        CurlFetch.GetAsync(
            ["-L", "--silent", "--show-error", .. FetchLimitArguments(retries, maxTimeSeconds), .. UserAgentArguments(userAgent), .. headers ?? []],
            url, FetchBound(retries, maxTimeSeconds), ct);

    /// <summary>
    /// Performs a HEAD request and converts the Last-Modified header to a date-based version (YYYY.M.D).
    /// </summary>
    private static async Task<string?> FetchLastModifiedVersionAsync(string url, CancellationToken ct)
    {
        using var process = await CurlProcess.StartAsync(["--head", "-L", "--silent", "--max-time", "15"], url, ct);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        if (!await RunChildProcesses.WaitOrKillAsync(process, TimeSpan.FromSeconds(20), ct))
        {
            return null;
        }

        var stdout = await stdoutTask;
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout)) return null;

        // Parse Last-Modified header: "Last-Modified: Thu, 26 Mar 2026 19:56:26 GMT"
        var match = Regex.Match(stdout, @"Last-Modified:\s*(.+)", RegexOptions.IgnoreCase);
        if (!match.Success) return null;

        if (DateTimeOffset.TryParse(match.Groups[1].Value.Trim(), out var dt))
            return $"{dt.Year}.{dt.Month}.{dt.Day}";

        return null;
    }
}
