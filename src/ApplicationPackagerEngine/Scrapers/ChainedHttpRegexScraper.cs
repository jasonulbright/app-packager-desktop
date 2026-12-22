using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Multi-hop page crawl. Each hop fetches a URL and applies a regex; the capture
/// substitutes into the next hop's URL template as {capture} (or {captureN} for an
/// earlier hop). Named groups "version" and "url" collect the results, a later hop
/// overriding an earlier one.
///
/// Derives from HttpRegexScraper so that download-URL resolution treats it as a
/// regex scraper; every fetch and extraction path is overridden.
/// </summary>
public sealed class ChainedHttpRegexScraper : HttpRegexScraper
{
    public override string Type => "ChainedHttpRegex";

    public override async Task<string?> GetLatestVersionAsync(VersionScraperConfig config, CancellationToken ct = default)
    {
        var (version, _) = await CrawlAsync(config, ct);
        return version;
    }

    public override async Task<(string? Version, string? DownloadUrl)> GetVersionAndDownloadUrlAsync(
        VersionScraperConfig config, CancellationToken ct = default)
        => await CrawlAsync(config, ct);

    /// <summary>
    /// Runs the hops of <paramref name="config"/>. Shared with the FileVersion
    /// scraper, whose hops locate the installer whose resource carries the version.
    /// </summary>
    public static async Task<(string? Version, string? DownloadUrl)> CrawlAsync(
        VersionScraperConfig config, CancellationToken ct)
    {
        if (config.Hops is null || config.Hops.Count == 0)
            return (null, null);

        var ua = config.NoUserAgent ? null : UserAgent;
        var headers = CurlHeaders.Arguments(config.RequestHeaders);
        var fallsBack = config.Hops.Any(h => h.FallBackToLowerMatch);

        return await RunHopAsync(new CrawlState([], [], null, null, null, null), 0) ?? (null, null);

        async Task<(string?, string?)?> RunHopAsync(CrawlState state, int index)
        {
            if (index >= config.Hops.Count) return (state.Version, state.DownloadUrl);

            var hop = config.Hops[index];
            var template = string.IsNullOrWhiteSpace(hop.Url)
                ? (index == 0 ? config.Url : null)
                : hop.Url;
            if (string.IsNullOrWhiteSpace(template)) return null;

            var url = Substitute(template, state.Captures, state.Version);
            var relativeTemplate = !template.Contains("://", StringComparison.Ordinal);
            url = ResolveUrl(state.Url, url);
            if (url is null) return null;
            if (ImportedRunScope.Active)
                GuardCrossHost(template, url, relativeTemplate, state.Url, state.Captures, state.Hosts, state.Version, state.VersionHost);

            var content = fallsBack ? await ListingPageAsync(url, ct, ua, headers) : await FetchViaIwrAsync(url, ct, ua, headers);
            if (content is null) return null;

            foreach (var match in CandidateMatches(content, hop))
            {
                var hopVersion = GroupValue(match, "version");
                var hopUrl = GroupValue(match, "url");
                var next = new CrawlState(
                    [.. state.Captures, GroupValue(match, "capture") ?? (match.Groups.Count > 1 ? match.Groups[1].Value : "")],
                    [.. state.Hosts, HostOf(url) ?? ""],
                    url,
                    hopVersion ?? state.Version,
                    hopVersion is not null ? HostOf(url) : state.VersionHost,
                    hopUrl is not null ? ResolveUrl(url, WebUtilityDecode(hopUrl)) : state.DownloadUrl);
                var result = await RunHopAsync(next, index + 1);
                if (result is not null) return result;
            }
            return null;
        }
    }

    /// <summary>
    /// A page of a crawl that can fall back to a lower folder: the body of an answer, or null for 404, a folder that is not there.
    /// Any other failure throws, because an older release must not stand in for a newer one that the server did not hand out.
    /// </summary>
    private static async Task<string?> ListingPageAsync(string url, CancellationToken ct, string? userAgent, IReadOnlyList<string> headers)
    {
        var page = await FetchPageAsync(url, ct, userAgent, headers);
        if (page.ExitCode == 0 && page.Status == 404) return null;
        if (page.ExitCode != 0 || (page.Status is { } status && !FetchFailure.IsSuccess(status)))
            throw new FetchFailedException(page.Failure ?? $"The page {url} could not be read.");
        return page.Content ?? "";
    }

    private sealed record CrawlState(IReadOnlyList<string> Captures, IReadOnlyList<string> Hosts, string? Url,
        string? Version, string? VersionHost, string? DownloadUrl);

    /// <summary>The most listing entries a hop with FallBackToLowerMatch tries before the crawl gives up.</summary>
    private const int MaxFallbackMatches = 5;

    /// <summary>The matches a hop may continue with: the selected one, or with FallBackToLowerMatch the next lower ones too.</summary>
    private static IEnumerable<Match> CandidateMatches(string content, ScraperHop hop)
    {
        var selected = SelectMatch(content, hop);
        if (selected is null) return [];
        if (!hop.SelectHighestVersion || !hop.FallBackToLowerMatch) return [selected];
        return VendorLimits.Matches(content, hop.Pattern, RegexOptions.Multiline)
            .Select(m => (Match: m, Version: LooseVersion.TryParse(VersionKey(m))))
            .Where(c => c.Version is not null)
            .OrderByDescending(c => c.Version!)
            .DistinctBy(c => VersionKey(c.Match))
            .Take(MaxFallbackMatches)
            .Select(c => c.Match);
    }

    private static string? VersionKey(Match match)
        => GroupValue(match, "version") ?? GroupValue(match, "capture") ?? (match.Groups.Count > 1 ? match.Groups[1].Value : null);

    private static string? HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : null;

    /// <summary>
    /// A hop of an imported definition: a value that was read from one host goes into a request to another host only as a short version, and a
    /// relative hop stays on the host of the hop before it ("Imported definitions run with no ambient credentials", rule 2; "Validation", rules 7 and 8).
    /// </summary>
    private static void GuardCrossHost(string template, string url, bool relativeTemplate, string? currentUrl, IReadOnlyList<string> captures,
        IReadOnlyList<string> captureHosts, string? version, string? versionHost)
    {
        var host = HostOf(url) ?? "";
        if (relativeTemplate && currentUrl is not null && !host.Equals(HostOf(currentUrl) ?? "", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A relative hop of this definition leaves the host of the hop before it. The request is refused.");
        void Check(string value, string? origin, string name)
        {
            if (origin is not null && !origin.Equals(host, StringComparison.OrdinalIgnoreCase) && !Services.VendorImport.CapturedValueRules.IsShortVersion(value))
                throw new InvalidOperationException($"The value {name} was read from {origin} and goes into a request to {host}, and it is not a short version. The request is refused.");
        }
        for (var i = 0; i < captures.Count; i++)
            if (template.Contains($"{{capture{i}}}", StringComparison.OrdinalIgnoreCase)) Check(captures[i], captureHosts[i], $"{{capture{i}}}");
        if (captures.Count > 0 && template.Contains("{capture}", StringComparison.OrdinalIgnoreCase)) Check(captures[^1], captureHosts[^1], "{capture}");
        if (version is not null && template.Contains("{version}", StringComparison.OrdinalIgnoreCase)) Check(version, versionHost, "{version}");
    }

    private static Match? SelectMatch(string content, ScraperHop hop)
    {
        if (string.IsNullOrWhiteSpace(hop.Pattern)) return null;

        var matches = VendorLimits.Matches(content, hop.Pattern, RegexOptions.Multiline);
        if (matches.Count == 0) return null;
        if (!hop.SelectHighestVersion) return matches[0];

        Match? best = null;
        LooseVersion? bestVersion = null;
        foreach (Match m in matches)
        {
            var key = GroupValue(m, "capture") ?? (m.Groups.Count > 1 ? m.Groups[1].Value : null);
            var parsed = LooseVersion.TryParse(GroupValue(m, "version") ?? key);
            if (parsed is null) continue;
            if (bestVersion is null || parsed.CompareTo(bestVersion) > 0)
            {
                bestVersion = parsed;
                best = m;
            }
        }
        return best ?? matches[0];
    }

    private static string? GroupValue(Match match, string name)
    {
        var group = match.Groups[name];
        return group.Success ? group.Value : null;
    }

    public static string Substitute(string template, IReadOnlyList<string> captures, string? version)
    {
        var result = template;
        for (var i = 0; i < captures.Count; i++)
            result = result.Replace($"{{capture{i}}}", captures[i], StringComparison.OrdinalIgnoreCase);
        if (captures.Count > 0)
            result = result.Replace("{capture}", captures[^1], StringComparison.OrdinalIgnoreCase);
        if (version is not null)
            result = result.Replace("{version}", version, StringComparison.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>
    /// Resolves a possibly relative URL against the URL of the page it came from.
    /// </summary>
    public static string? ResolveUrl(string? baseUrl, string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.Contains("://")) return url;
        if (baseUrl is null) return null;
        return Uri.TryCreate(new Uri(baseUrl), url, out var absolute) ? absolute.AbsoluteUri : null;
    }

    private static string WebUtilityDecode(string value)
        => value.Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase);
}
