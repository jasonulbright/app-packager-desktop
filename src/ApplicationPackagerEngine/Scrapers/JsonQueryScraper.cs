using ApplicationPackagerEngine.Services;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Scrapes a JSON API endpoint and extracts a version string using a simple
/// path-based query expression. Covers apps whose version info comes from
/// structured JSON APIs (dotnet releases-index, Edge updates, endoflife.date, etc.).
///
/// Query syntax (in the Pattern field):
///   property                     — object property access
///   [N]                          — array index access
///   [?key=value]                 — first array element where key equals value
///   [?key!=value]                — first array element where key does NOT equal value
///   [?k1=v1,k2=v2]              — first element matching ALL conditions (AND)
///   [max:field]                  — array element whose field holds the highest version
///   property[?filter].field      — chained navigation
///
/// Examples:
///   releases-index[?channel-version=8.0].latest-runtime
///   [?Product=Stable].Releases[?Architecture=x64,Platform=Windows].ProductVersion
///   [?lts!=false].version
///   [?cycle=13].latest
///   [0].latest
/// </summary>
public sealed class JsonQueryScraper : IVersionScraper
{
    public string Type => "JsonQuery";

    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";

    public async Task<string?> GetLatestVersionAsync(VersionScraperConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Url) || string.IsNullOrWhiteSpace(config.Pattern))
            return null;

        var (version, _) = await ResolveAsync(config, ct, withDownloadUrl: false);
        return version;
    }

    /// <summary>
    /// Fetches JSON and evaluates both the version pattern and optional DownloadUrlQuery in a single request.
    /// </summary>
    public async Task<(string? Version, string? DownloadUrl)> GetVersionAndDownloadUrlAsync(
        VersionScraperConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Url) || string.IsNullOrWhiteSpace(config.Pattern))
            return (null, null);

        return await ResolveAsync(config, ct, withDownloadUrl: true);
    }

    /// <summary>
    /// One request, one release: for a releases/latest address of the GitHub API the list is read and the query runs on each published release,
    /// newest first, until one gives a value; the download query then runs on that same release.
    /// </summary>
    private static async Task<(string? Version, string? DownloadUrl)> ResolveAsync(VersionScraperConfig config, CancellationToken ct, bool withDownloadUrl)
    {
        var listUrl = GitHubReleases.ListUrlFor(config.Url);
        var fetched = await FetchJsonAsync(listUrl ?? config.Url, config.NoUserAgent, ct, CurlHeaders.Arguments(config.RequestHeaders));
        // The error answer of the GitHub API is JSON that no query reads, so every non-2xx answer of it is a failure.
        if (fetched.Failure is not null && (fetched.ExitCode != 0 || GitHubReleases.IsApi(config.Url))) throw new FetchFailedException(fetched.Failure);
        if (fetched.Content is null)
        {
            if (fetched.Failure is not null) throw new FetchFailedException(fetched.Failure);
            return (null, null);
        }

        try
        {
            if (listUrl is not null)
            {
                using var list = GitHubReleases.ParseList(fetched.Content, config.Url);
                var published = GitHubReleases.Published(list.RootElement);
                if (published.Count == 0)
                    throw new FetchFailedException($"The newest {list.RootElement.GetArrayLength()} releases of {GitHubReleases.RepositoryOf(config.Url)} are all drafts or pre-releases.");
                foreach (var release in published)
                {
                    if (EvaluateQuery(release, config.Pattern) is not { } found) continue;
                    var url = withDownloadUrl && !string.IsNullOrEmpty(config.DownloadUrlQuery) ? EvaluateQuery(release, config.DownloadUrlQuery) : null;
                    return (found, url);
                }
                throw new FetchFailedException(
                    $"None of the {published.Count} newest published releases of {GitHubReleases.RepositoryOf(config.Url)} gives a value for the query {FetchFailure.OneLine(config.Pattern, 60)}.");
            }

            using var doc = JsonDocument.Parse(fetched.Content);
            var version = EvaluateQuery(doc.RootElement, config.Pattern);
            if (version is null && fetched.Failure is not null) throw new FetchFailedException(fetched.Failure);
            string? downloadUrl = null;
            if (withDownloadUrl && !string.IsNullOrEmpty(config.DownloadUrlQuery))
                downloadUrl = EvaluateQuery(doc.RootElement, config.DownloadUrlQuery);
            return (version, downloadUrl);
        }
        catch (JsonException)
        {
            throw new FetchFailedException(fetched.Failure
                ?? $"The answer from {(Uri.TryCreate(config.Url, UriKind.Absolute, out var uri) ? uri.Host : "the host")} is not JSON; it starts \"{FetchFailure.OneLine(fetched.Content, 120)}\".");
        }
        catch (Exception ex) when (ex is not (FetchFailedException or OperationCanceledException))
        {
            return (null, null);
        }
    }

    /// <summary>
    /// Evaluates a query path against a JSON element, returning the final string value.
    /// </summary>
    internal static string? EvaluateQuery(JsonElement root, string query)
    {
        var current = root;
        var segments = ParseSegments(query);

        foreach (var segment in segments)
        {
            if (segment.Property is not null)
            {
                if (current.ValueKind != JsonValueKind.Object)
                    return null;
                if (!current.TryGetProperty(segment.Property, out var prop))
                    return null;
                current = prop;
            }

            if (segment.ArrayAccess is not null)
            {
                if (current.ValueKind != JsonValueKind.Array)
                    return null;

                current = segment.ArrayAccess switch
                {
                    IndexAccess idx => GetByIndex(current, idx.Index),
                    FilterAccess filter => FindFirstMatch(current, filter.Conditions),
                    MaxVersionAccess max => FindHighestVersion(current, max.Field),
                    _ => throw new InvalidOperationException()
                };

                if (current.ValueKind == JsonValueKind.Undefined)
                    return null;
            }
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.GetRawText(),
            _ => current.GetRawText()
        };
    }

    private static JsonElement GetByIndex(JsonElement array, int index)
    {
        if (index < 0 || index >= array.GetArrayLength())
            return default;
        return array[index];
    }

    private static JsonElement FindFirstMatch(JsonElement array, List<FilterCondition> conditions)
    {
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            if (conditions.All(c => MatchesCondition(item, c)))
                return item;
        }
        return default;
    }

    /// <summary>
    /// Returns the array element whose <paramref name="field"/> holds the highest version.
    /// Ties keep the first occurrence.
    /// </summary>
    private static JsonElement FindHighestVersion(JsonElement array, string field)
    {
        JsonElement best = default;
        LooseVersion? bestVersion = null;

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!item.TryGetProperty(field, out var prop)) continue;

            var parsed = LooseVersion.TryParse(GetStringValue(prop));
            if (parsed is null) continue;

            if (bestVersion is null || parsed.CompareTo(bestVersion) > 0)
            {
                bestVersion = parsed;
                best = item;
            }
        }

        return best;
    }

    private static bool MatchesCondition(JsonElement obj, FilterCondition condition)
    {
        if (!obj.TryGetProperty(condition.Key, out var prop))
            return condition.IsNegated; // missing key: negated matches, positive doesn't

        var matches = condition.Value switch
        {
            "false" => prop.ValueKind == JsonValueKind.False,
            "true" => prop.ValueKind == JsonValueKind.True,
            "null" => prop.ValueKind == JsonValueKind.Null,
            _ => GetStringValue(prop) == condition.Value
        };

        return condition.IsNegated ? !matches : matches;
    }

    private static string? GetStringValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => "null",
            _ => element.GetRawText()
        };
    }

    private static List<QuerySegment> ParseSegments(string query)
    {
        var segments = new List<QuerySegment>();
        var remaining = query.AsSpan().Trim();

        while (remaining.Length > 0)
        {
            if (remaining[0] == '.')
                remaining = remaining[1..];

            if (remaining.Length == 0) break;

            string? property = null;
            IArrayAccess? arrayAccess = null;

            if (remaining[0] != '[')
            {
                var end = remaining.IndexOfAny(['.', '[']);
                if (end < 0) end = remaining.Length;
                property = remaining[..end].ToString();
                remaining = remaining[end..];
            }

            if (remaining.Length > 0 && remaining[0] == '[')
            {
                var close = remaining.IndexOf(']');
                if (close < 0) break;

                var inner = remaining[1..close].ToString();
                remaining = remaining[(close + 1)..];

                if (inner.StartsWith('?'))
                    arrayAccess = ParseFilter(inner[1..]);
                else if (inner.StartsWith("max:", StringComparison.OrdinalIgnoreCase))
                    arrayAccess = new MaxVersionAccess(inner[4..].Trim());
                else if (int.TryParse(inner, out var idx))
                    arrayAccess = new IndexAccess(idx);
            }

            if (property is not null || arrayAccess is not null)
                segments.Add(new QuerySegment(property, arrayAccess));
        }

        return segments;
    }

    private static FilterAccess ParseFilter(string filterExpr)
    {
        var conditions = new List<FilterCondition>();
        foreach (var part in filterExpr.Split(','))
        {
            var trimmed = part.Trim();
            if (trimmed.Contains("!="))
            {
                var kv = trimmed.Split("!=", 2);
                conditions.Add(new FilterCondition(kv[0].Trim(), kv[1].Trim(), IsNegated: true));
            }
            else if (trimmed.Contains('='))
            {
                var kv = trimmed.Split('=', 2);
                conditions.Add(new FilterCondition(kv[0].Trim(), kv[1].Trim(), IsNegated: false));
            }
        }
        return new FilterAccess(conditions);
    }

    private record QuerySegment(string? Property, IArrayAccess? ArrayAccess);
    private interface IArrayAccess;
    private record IndexAccess(int Index) : IArrayAccess;
    private record FilterAccess(List<FilterCondition> Conditions) : IArrayAccess;
    private record MaxVersionAccess(string Field) : IArrayAccess;
    private record FilterCondition(string Key, string Value, bool IsNegated);

    private static Task<CurlFetch.Result> FetchJsonAsync(string url, bool noUserAgent, CancellationToken ct, IReadOnlyList<string>? headers = null)
    {
        // Some feeds sit behind a wall that answers an HTML error page to a
        // browser User-Agent and the JSON to curl's own.
        string[] ua = noUserAgent ? [] : ["-A", UserAgent];

        return CurlFetch.GetAsync(["-L", "--silent", "--show-error", "--max-time", "25", .. ua, .. headers ?? []], url, TimeSpan.FromSeconds(30), ct);
    }
}
