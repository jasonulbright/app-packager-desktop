using System.Text.Json;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// The winget-cli release read from github.com, for a network that blocks api.github.com and for a used up API rate limit.
/// releases/latest redirects to the newest stable tag, and releases/expanded_assets/&lt;tag&gt; holds the download links and the
/// SHA-256 digests. The result has the shape of the API answer, so the queries of the definition read it unchanged.
/// </summary>
public static partial class WinGetReleasePage
{
    /// <summary>The fixed sentence for a fetch that neither host answered.</summary>
    public const string NoPathText =
        "github.com gave no usable answer for the release either. Allow github.com and release-assets.githubusercontent.com. The Microsoft Store is not used.";

    private const string Releases = "/microsoft/winget-cli/releases";

    /// <summary>The web address of GitHub. Tests replace it to read a loopback server.</summary>
    internal static string WebBase { get; set; } = "https://github.com";

    [GeneratedRegex(@"^v\d+(\.\d+){2,3}$")]
    private static partial Regex StableTag();

    [GeneratedRegex(@"<li[\s>]")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"sha256:(?<hash>[0-9a-fA-F]{64})")]
    private static partial Regex Digest();

    /// <summary>True for the API addresses of the winget-cli releases: the list and releases/latest.</summary>
    public static bool AppliesTo(string url) =>
        GitHubReleases.IsApi(url)
        && new Uri(url).AbsolutePath.TrimEnd('/') is var path
        && (path.Equals("/repos" + Releases, StringComparison.OrdinalIgnoreCase)
            || path.Equals("/repos" + Releases + "/latest", StringComparison.OrdinalIgnoreCase));

    /// <summary>The release as the API gives it (a list for the list address), or null when github.com gives none.</summary>
    public static async Task<string?> ReadAsync(string url, CancellationToken ct)
    {
        // A rate limit answer of github.com is no release; the failure of the API stays the message.
        try { return await ReadPagesAsync(url, ct); }
        catch (InvalidOperationException) { return null; }
    }

    private static async Task<string?> ReadPagesAsync(string url, CancellationToken ct)
    {
        var redirect = await CurlFetch.SendAsync(
            ["--silent", "--show-error", "--max-time", "30", "-o", "NUL", "-w", "%{redirect_url}"],
            WebBase + Releases + "/latest", TimeSpan.FromSeconds(35), ct);
        var prefix = WebBase + Releases + "/tag/";
        var target = redirect.ExitCode == 0 ? redirect.Content?.Trim() : null;
        if (target is null || !target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var tag = target[prefix.Length..];
        if (!StableTag().IsMatch(tag)) return null;

        var page = await CurlFetch.SendAsync(
            ["-L", "--silent", "--show-error", "--max-time", "60"],
            $"{WebBase}{Releases}/expanded_assets/{tag}", TimeSpan.FromSeconds(65), ct);
        if (page.Failure is not null || page.Content is null) return null;

        var release = FromPage(page.Content, tag);
        if (release is null) return null;
        return new Uri(url).AbsolutePath.TrimEnd('/').EndsWith("/latest", StringComparison.OrdinalIgnoreCase)
            ? JsonSerializer.Serialize(release)
            : JsonSerializer.Serialize(new[] { release });
    }

    /// <summary>
    /// The release that an asset list page holds, or null when it holds no asset of this tag with a digest. Each list entry is
    /// read on its own, so an asset never takes the digest of another one.
    /// </summary>
    private static Dictionary<string, object>? FromPage(string html, string tag)
    {
        var link = new Regex($"href=\"(?<path>{Regex.Escape(Releases)}/download/{Regex.Escape(tag)}/(?<name>[^\"/]+))\"");
        var assets = new List<Dictionary<string, string>>();
        foreach (var entry in ListItem().Split(html))
        {
            if (link.Match(entry) is not { Success: true } found || Digest().Match(entry) is not { Success: true } digest) continue;
            assets.Add(new()
            {
                ["name"] = Uri.UnescapeDataString(found.Groups["name"].Value),
                ["digest"] = "sha256:" + digest.Groups["hash"].Value,
                ["browser_download_url"] = "https://github.com" + found.Groups["path"].Value
            });
        }
        return assets.Count == 0 ? null : new() { ["tag_name"] = tag, ["draft"] = false, ["prerelease"] = false, ["assets"] = assets };
    }
}
