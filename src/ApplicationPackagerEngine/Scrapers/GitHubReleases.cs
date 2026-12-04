using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Reads a GitHub release the way a person picks one: of the published releases (no draft, no pre-release) that carry what the
/// definition looks for, the one with the highest version; the publication date only breaks a tie, because a maintenance release of an
/// older line can be published after a newer line. The address releases/latest names one release that GitHub chose, which can be the
/// release without its Windows installer or an older release when a cache answers. The scrapers read the list releases?per_page=30
/// instead and choose from it.
/// </summary>
public static partial class GitHubReleases
{
    public const int PageSize = 30;

    [GeneratedRegex(@"^/repos/(?<owner>[^/]+)/(?<repo>[^/]+)/releases/latest/?$", RegexOptions.IgnoreCase)]
    private static partial Regex LatestPath();

    [GeneratedRegex(@"^/repos/(?<owner>[^/]+)/(?<repo>[^/]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex RepositoryPath();

    /// <summary>True for the GitHub API host. Tests replace it to read a loopback server.</summary>
    internal static Func<Uri, bool> IsApiHost { get; set; } = uri => uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the address is on the GitHub API host.</summary>
    public static bool IsApi(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsApiHost(uri);

    /// <summary>The list address for a releases/latest address, or null for any other address.</summary>
    public static string? ListUrlFor(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsApiHost(uri)) return null;
        var match = LatestPath().Match(uri.AbsolutePath);
        if (!match.Success) return null;
        return $"{uri.GetLeftPart(UriPartial.Authority)}/repos/{match.Groups["owner"].Value}/{match.Groups["repo"].Value}/releases?per_page={PageSize}";
    }

    /// <summary>owner/repo of a GitHub API address, or the host when the address names no repository.</summary>
    public static string RepositoryOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "the repository";
        var match = RepositoryPath().Match(uri.AbsolutePath);
        return match.Success ? $"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}" : uri.Host;
    }

    /// <summary>Parses a release list. Throws a plain sentence when the answer is not a list: an error object of GitHub, a page, or an empty list.</summary>
    public static JsonDocument ParseList(string json, string url)
    {
        var repository = RepositoryOf(url);
        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException)
        {
            throw new FetchFailedException($"The answer for the release list of {repository} is not JSON; it starts \"{FetchFailure.OneLine(json, 120)}\".");
        }
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) return document;
        var reason = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
            ? $"GitHub answered \"{FetchFailure.OneLine(message.GetString(), 120)}\" for the release list of {repository}."
            : root.ValueKind == JsonValueKind.Array ? $"GitHub lists no releases for {repository}."
            : $"The answer for the release list of {repository} is not a list of releases.";
        document.Dispose();
        throw new FetchFailedException(reason);
    }

    /// <summary>The published releases (no draft, no pre-release) of a list, newest publication first. A release without a date goes last.</summary>
    public static IReadOnlyList<JsonElement> Published(JsonElement list) =>
        list.EnumerateArray()
            .Where(release => release.ValueKind == JsonValueKind.Object && !IsTrue(release, "draft") && !IsTrue(release, "prerelease"))
            .OrderByDescending(PublishedAt)
            .ToList();

    /// <summary>
    /// The release with the highest version that <paramref name="versionOf"/> reads from it, or null when it reads none. The releases
    /// come newest publication first, and the first one keeps a tie. A value without a digit cannot be ordered and is taken only when
    /// no release gives one with a digit.
    /// </summary>
    public static (T Release, string Version)? Highest<T>(IEnumerable<T> newestFirst, Func<T, string?> versionOf)
    {
        (T Release, string Version)? best = null;
        LooseVersion? bestVersion = null;
        foreach (var release in newestFirst)
        {
            if (versionOf(release) is not { } version) continue;
            var parsed = LooseVersion.TryParse(version);
            if (best is null || (parsed is not null && (bestVersion is null || parsed.CompareTo(bestVersion) > 0)))
            {
                best = (release, version);
                bestVersion = parsed;
            }
        }
        return best;
    }

    /// <summary>
    /// The JSON text of the published release with the highest version that <paramref name="versionOf"/> reads; null from it means that
    /// the release does not carry what the definition looks for. A release that <paramref name="preferred"/> accepts wins over any
    /// other. Throws when the list holds no published release, or none that gives a version.
    /// </summary>
    public static string ChooseText(string json, string url, Func<string, string?> versionOf, Func<string, bool>? preferred = null)
    {
        using var document = ParseList(json, url);
        var published = Published(document.RootElement);
        var repository = RepositoryOf(url);
        if (published.Count == 0)
            throw new FetchFailedException($"The newest {document.RootElement.GetArrayLength()} releases of {repository} are all drafts or pre-releases.");
        var texts = published.Select(release => release.GetRawText()).ToList();
        if (preferred is not null && texts.FirstOrDefault(preferred) is { } wanted) return wanted;
        if (Highest(texts, versionOf) is { } chosen) return chosen.Release;
        var newest = published[0].TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() : "?";
        throw new FetchFailedException(
            $"None of the {published.Count} newest published releases of {repository} carries what the version pattern looks for (the newest is {FetchFailure.OneLine(newest, 40)}).");
    }

    /// <summary>The version that the Pattern of a regular-expression definition reads from a release text.</summary>
    public static Func<string, string?> PatternVersion(string pattern, bool selectHighest) =>
        text => HttpRegexScraper.ExtractVersion(text, pattern, selectHighest);

    private static bool IsTrue(JsonElement release, string name) =>
        release.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static DateTimeOffset PublishedAt(JsonElement release) =>
        release.TryGetProperty("published_at", out var value) && value.ValueKind == JsonValueKind.String
        && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : DateTimeOffset.MinValue;
}
