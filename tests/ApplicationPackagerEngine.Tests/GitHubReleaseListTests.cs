using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A releases/latest address is read as the release list, and the newest published release that carries what the definition looks
/// for wins. The loopback server stands in for api.github.com.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class GitHubReleaseListTests : IDisposable
{
    private const string BrunoHash = "1111111111111111111111111111111111111111111111111111111111111111";
    private const string OlderBrunoHash = "2222222222222222222222222222222222222222222222222222222222222222";

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly Func<Uri, bool> _isApiHost = GitHubReleases.IsApiHost;
    private readonly Func<bool> _chosen = WindowsProxy.UserChoseProxy;

    public GitHubReleaseListTests()
    {
        GitHubReleases.IsApiHost = uri => uri.IsLoopback;
        WindowsProxy.UserChoseProxy = () => false;
    }

    public void Dispose()
    {
        GitHubReleases.IsApiHost = _isApiHost;
        WindowsProxy.UserChoseProxy = _chosen;
    }

    private static Dictionary<string, object?> Release(string tag, string published, string[] assets, bool draft = false, bool prerelease = false, string? hash = null) => new()
    {
        ["tag_name"] = tag,
        ["name"] = tag,
        ["draft"] = draft,
        ["prerelease"] = prerelease,
        ["published_at"] = published,
        ["assets"] = assets.Select(a => new Dictionary<string, object?>
        {
            ["name"] = a,
            ["digest"] = "sha256:" + (hash ?? BrunoHash),
            ["browser_download_url"] = $"https://github.com/o/r/releases/download/{tag}/{a}"
        }).ToArray()
    };

    private static string List(params Dictionary<string, object?>[] releases) => JsonSerializer.Serialize(releases, Pretty);

    private static (string, byte[]) Json(string body, int status = 200) =>
        ($"HTTP/1.1 {status} OK\r\nContent-Type: application/json; charset=utf-8", Encoding.UTF8.GetBytes(body));

    private static LoopbackFileServer Serve(string path, (string, byte[]) answer) =>
        new(new Dictionary<string, byte[]>(), new Dictionary<string, (string, byte[])> { [path] = answer });

    private static VersionScraperConfig Bruno(LoopbackFileServer server)
    {
        var scraper = DefinitionFixture.Load("bruno.json").VersionScraper;
        scraper.Url = server.Url("repos/usebruno/bruno/releases/latest");
        return scraper;
    }

    private static VersionScraperConfig GitHubCli(LoopbackFileServer server)
    {
        var scraper = DefinitionFixture.Load("githubcli.json").VersionScraper;
        scraper.Url = server.Url("repos/cli/cli/releases/latest");
        return scraper;
    }

    private static readonly string[] BrunoAssets = ["bruno_{0}_x64_win.msi", "bruno_{0}_linux.deb"];

    private static string[] BrunoFiles(string version) => BrunoAssets.Select(a => string.Format(a, version)).ToArray();

    public static TheoryData<string, string> ListsWithTheirExpectedBrunoVersion() => new()
    {
        // Newest is a pre-release: skipped.
        { List(Release("v3.0.0-beta", "2026-12-01T10:00:00Z", BrunoFiles("3.0.0"), prerelease: true),
               Release("v2.9.0", "2026-11-20T10:00:00Z", BrunoFiles("2.9.0"))), "2.9.0" },
        // Newest is a draft: skipped.
        { List(Release("v3.0.0", "2026-12-01T10:00:00Z", BrunoFiles("3.0.0"), draft: true),
               Release("v2.9.0", "2026-11-20T10:00:00Z", BrunoFiles("2.9.0"))), "2.9.0" },
        // Newest has no Windows asset: the newest release that has one.
        { List(Release("v3.0.0", "2026-12-01T10:00:00Z", ["bruno_3.0.0_linux.deb"]),
               Release("v2.9.0", "2026-11-20T10:00:00Z", BrunoFiles("2.9.0"))), "2.9.0" },
        // Newest is fine.
        { List(Release("v3.0.0", "2026-12-01T10:00:00Z", BrunoFiles("3.0.0")),
               Release("v2.9.0", "2026-11-20T10:00:00Z", BrunoFiles("2.9.0"))), "3.0.0" },
        // The list order is not the publication order: the newest publication wins.
        { List(Release("v2.9.0", "2026-11-20T10:00:00Z", BrunoFiles("2.9.0")),
               Release("v3.0.0", "2026-12-01T10:00:00Z", BrunoFiles("3.0.0"))), "3.0.0" },
    };

    [Theory]
    [MemberData(nameof(ListsWithTheirExpectedBrunoVersion))]
    public async Task ABrunoLikeDefinitionTakesTheNewestPublishedReleaseWithTheWindowsAsset(string list, string expected)
    {
        using var server = Serve("repos/usebruno/bruno/releases", Json(list));

        var version = await new HttpRegexScraper().GetLatestVersionAsync(Bruno(server));

        Assert.Equal(expected, version);
        var request = Assert.Single(server.Requests);
        Assert.StartsWith("GET /repos/usebruno/bruno/releases?per_page=30 ", request);
    }

    [Theory]
    [InlineData("cmake.json", "Kitware/CMake", "cmake-{0}-windows-x86_64.msi", "4.4.3", "4.3.5", "4.2.8")]
    [InlineData("mattermost.json", "mattermost/desktop", "mattermost-desktop-{0}-win-x64.msi", "6.4.0", "6.2.6", "5.13.8")]
    public async Task AMaintenanceReleaseOfAnOlderLinePublishedLaterDoesNotWin(
        string file, string repository, string asset, string newest, string backport, string older)
    {
        Dictionary<string, object?> Line(string version, string published, string hash) =>
            Release("v" + version, published, [string.Format(asset, version)], hash: hash);
        var list = List(
            Line(older, "2026-12-03T10:00:00Z", OlderBrunoHash),
            Line(backport, "2026-12-02T10:00:00Z", OlderBrunoHash),
            Line(newest, "2026-11-01T10:00:00Z", BrunoHash));
        using var server = Serve($"repos/{repository}/releases", Json(list));
        var config = DefinitionFixture.Load(file).VersionScraper;
        config.Url = server.Url($"repos/{repository}/releases/latest");
        config.PayloadHashQuery = "\"digest\":\\s*\"sha256:(?<hash>[0-9a-f]{64})\"";
        config.BuildQuery = "\"tag_name\":\\s*\"v(?<build>[\\d.]+)\"";

        var (version, url) = await new HttpRegexScraper().GetVersionAndDownloadUrlAsync(config);

        Assert.Equal(newest, version);
        if (url is not null) Assert.Contains(newest, url);
        // The hash and the build come from the release of that version, and without a version from the highest one.
        foreach (var asked in new[] { version, null })
            Assert.Contains(BrunoHash, await StagingService.ResolveFeedHashAsync(config, asked));
        Assert.Equal(newest, await StagingService.ResolveFeedBuildAsync(config, version!));
    }

    [Fact]
    public async Task AReleaseOfAnotherComponentIsNotAWinMergeRelease()
    {
        var list = List(Release("v2.16.60.2", "2026-11-27T10:00:00Z", []), Release("Merge7z2409.0", "2024-12-05T10:00:00Z", []));
        using var server = Serve("repos/WinMerge/winmerge/releases", Json(list));
        var config = DefinitionFixture.Load("winmerge.json").VersionScraper;
        config.Url = server.Url("repos/WinMerge/winmerge/releases/latest");

        Assert.Equal("2.16.60.2", await new HttpRegexScraper().GetLatestVersionAsync(config));
    }

    [Fact]
    public async Task UnderscoredReleaseNumbersAreOrderedByNumber()
    {
        var list = List(
            Release("v1.9.1", "2026-12-03T10:00:00Z", ["OpenWebStart_windows-x64_1_9_1.exe"]),
            Release("v1.14.1", "2026-11-15T10:00:00Z", ["OpenWebStart_windows-x64_1_14_1.exe"]));
        using var server = Serve("repos/karakun/OpenWebStart/releases", Json(list));
        var config = DefinitionFixture.Load("openwebstart.json").VersionScraper;
        config.Url = server.Url("repos/karakun/OpenWebStart/releases/latest");

        Assert.Equal("1_14_1", await new HttpRegexScraper().GetLatestVersionAsync(config));
    }

    [Fact]
    public void ThePublicationDateOnlyBreaksATieOfVersions()
    {
        var releases = new[] { ("first", "2.0.0"), ("second", "2.0"), ("third", "1.9"), ("word", "nightly") };

        Assert.Equal("first", GitHubReleases.Highest(releases, r => r.Item2)!.Value.Release.Item1);
        Assert.Equal("third", GitHubReleases.Highest(releases.Skip(2).Reverse(), r => r.Item2)!.Value.Release.Item1);
        Assert.Equal("word", GitHubReleases.Highest(releases.Skip(3), r => r.Item2)!.Value.Release.Item1);
        Assert.Null(GitHubReleases.Highest(releases, _ => null));
    }

    [Fact]
    public async Task ThePayloadHashLookupFollowsTheWindowsProxySetting()
    {
        using var proxy = new LoopbackFileServer(new Dictionary<string, byte[]>());
        var resolve = WindowsProxy.Resolve;
        var enabled = WindowsProxy.Enabled;
        WindowsProxy.Resolve = _ => new Uri(proxy.BaseUrl);
        try
        {
            var config = new VersionScraperConfig { Type = "HttpRegex", Url = "http://feed.invalid/hash.txt", Pattern = "(\\d+)", PayloadHashQuery = "([0-9a-f]{64})" };

            WindowsProxy.Enabled = () => false;
            await Assert.ThrowsAsync<FetchFailedException>(() => StagingService.ResolveFeedHashAsync(config, "1"));
            Assert.Empty(proxy.Requests);

            WindowsProxy.Enabled = () => true;
            await Assert.ThrowsAsync<FetchFailedException>(() => StagingService.ResolveFeedHashAsync(config, "1"));
            Assert.Contains("feed.invalid", Assert.Single(proxy.Requests));
        }
        finally { (WindowsProxy.Resolve, WindowsProxy.Enabled) = (resolve, enabled); }
    }

    [Theory]
    [InlineData("curl: (5) Unsupported proxy syntax in 'http://user:12/ab@proxy.example.test:8080'")]
    [InlineData("curl: (5) Could not resolve proxy: http://user:pa/ss?word@proxy.example.test:8080")]
    public void AProxyPasswordWithASlashDoesNotShow(string stderr)
    {
        var line = FetchFailure.OneLine(stderr, 300);

        Assert.DoesNotContain("user", line);
        Assert.DoesNotContain("ab@", line);
        Assert.DoesNotContain("word", line);
        Assert.Contains("***@proxy.example.test:8080", line);
    }

    [Theory]
    [InlineData("http://user:12/ab@proxy.example.test:8080")]
    [InlineData("user:12/ab@proxy.example.test:8080")]
    [InlineData("http://user:pa@ss@proxy.example.test:8080")]
    public void TheProxyNameHoldsTheHostAndThePortOnly(string proxy)
    {
        Assert.Equal("proxy.example.test:8080", FetchFailure.HostPort(proxy));
    }

    [Fact]
    public async Task TheDownloadAddressComesFromTheChosenReleaseAndNotFromAnotherOne()
    {
        var list = List(
            Release("v2.99.0", "2026-12-01T10:00:00Z", ["gh_2.99.0_linux_amd64.deb"]),
            Release("v2.98.0", "2026-11-20T10:00:00Z", ["gh_2.98.0_windows_amd64.msi", "gh_2.98.0_linux_amd64.deb"]),
            Release("v2.97.0", "2026-11-01T10:00:00Z", ["gh_2.97.0_windows_amd64.msi"]));
        using var server = Serve("repos/cli/cli/releases", Json(list));

        var (version, url) = await new HttpRegexScraper().GetVersionAndDownloadUrlAsync(GitHubCli(server));

        Assert.Equal("2.98.0", version);
        Assert.Equal("https://github.com/o/r/releases/download/v2.98.0/gh_2.98.0_windows_amd64.msi", url);
    }

    [Fact]
    public async Task ThePayloadHashComesFromTheChosenRelease()
    {
        var list = List(
            Release("v3.0.0", "2026-12-01T10:00:00Z", ["bruno_3.0.0_linux.deb"]),
            Release("v2.9.0", "2026-11-20T10:00:00Z", BrunoFiles("2.9.0"), hash: OlderBrunoHash));
        using var server = Serve("repos/usebruno/bruno/releases", Json(list));
        var config = Bruno(server);

        var version = await new HttpRegexScraper().GetLatestVersionAsync(config);
        var hash = await StagingService.ResolveFeedHashAsync(config, version);

        Assert.Equal("2.9.0", version);
        Assert.Equal(OlderBrunoHash, hash);
    }

    [Fact]
    public async Task AJsonQueryDefinitionTakesTheNewestPublishedRelease()
    {
        var list = List(
            Release("v3.0.0-rc1", "2026-12-01T10:00:00Z", [], prerelease: true),
            Release("v2.9.0", "2026-11-20T10:00:00Z", []));
        using var server = Serve("repos/dbeaver/dbeaver/releases", Json(list));
        var config = DefinitionFixture.Load("dbeaver.json").VersionScraper;
        config.Url = server.Url("repos/dbeaver/dbeaver/releases/latest");

        Assert.Equal("v2.9.0", await new JsonQueryScraper().GetLatestVersionAsync(config));
    }

    [Fact]
    public async Task ARStudioLikeTagsAddressIsReadAsItIs()
    {
        using var server = Serve("repos/rstudio/rstudio/tags", Json("""[{ "name": "v2026.01.0+100" }, { "name": "v2025.12.0+50" }]"""));
        var config = DefinitionFixture.Load("rstudio.json").VersionScraper;
        config.Url = server.Url("repos/rstudio/rstudio/tags?per_page=5");

        var version = await new ScraperRegistry().GetLatestVersionWithTransformAsync(config);

        Assert.Equal("2026.01.0-100", version.Display);
        Assert.StartsWith("GET /repos/rstudio/rstudio/tags?per_page=5 ", Assert.Single(server.Requests));
    }

    [Fact]
    public async Task AListAddressThatAlreadyExistsIsReadAsItIs()
    {
        using var server = Serve("repos/o/r/releases", Json(List(Release("v1.0.0", "2026-12-01T10:00:00Z", []))));
        var config = new VersionScraperConfig { Type = "HttpRegex", Url = server.Url("repos/o/r/releases?per_page=10"), Pattern = "\"tag_name\":\\s*\"v([\\d.]+)\"" };

        Assert.Equal("1.0.0", await new HttpRegexScraper().GetLatestVersionAsync(config));
        Assert.StartsWith("GET /repos/o/r/releases?per_page=10 ", Assert.Single(server.Requests));
    }

    [Fact]
    public async Task AnEmptyListSaysSo()
    {
        using var server = Serve("repos/usebruno/bruno/releases", Json("[]"));

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new HttpRegexScraper().GetLatestVersionAsync(Bruno(server)));

        Assert.Contains("lists no releases for usebruno/bruno", ex.Message);
    }

    [Fact]
    public async Task AListWithOnlyPreReleasesAndDraftsSaysSo()
    {
        var list = List(Release("v2.0.0-rc", "2026-12-01T10:00:00Z", BrunoFiles("2.0.0"), prerelease: true), Release("v1.0.0", "2026-11-01T10:00:00Z", BrunoFiles("1.0.0"), draft: true));
        using var server = Serve("repos/usebruno/bruno/releases", Json(list));

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new HttpRegexScraper().GetLatestVersionAsync(Bruno(server)));

        Assert.Contains("all drafts or pre-releases", ex.Message);
    }

    [Fact]
    public async Task AListWhereNoReleaseCarriesTheAssetNamesTheNewest()
    {
        using var server = Serve("repos/usebruno/bruno/releases", Json(List(Release("v3.0.0", "2026-12-01T10:00:00Z", ["other.zip"]))));

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new HttpRegexScraper().GetLatestVersionAsync(Bruno(server)));

        Assert.Contains("None of the 1 newest published releases of usebruno/bruno", ex.Message);
        Assert.Contains("v3.0.0", ex.Message);
    }

    [Fact]
    public async Task ARateLimitAnswerKeepsItsOwnMessage()
    {
        const string body = """{"message":"API rate limit exceeded for 203.0.113.7.","documentation_url":"https://docs.github.com/rest"}""";
        using var server = Serve("repos/usebruno/bruno/releases",
            ("HTTP/1.1 403 Forbidden\r\nContent-Type: application/json\r\nx-github-request-id: A1\r\nx-ratelimit-remaining: 0", Encoding.UTF8.GetBytes(body)));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new HttpRegexScraper().GetLatestVersionAsync(Bruno(server)));

        Assert.StartsWith("GitHub API rate limit reached for", ex.Message);
    }

    [Fact]
    public async Task AnHtmlBlockPageShowsTheStatusTheContentTypeAndTheStartOfThePage()
    {
        using var server = Serve("repos/usebruno/bruno/releases",
            ("HTTP/1.1 403 Forbidden\r\nContent-Type: text/html", Encoding.UTF8.GetBytes("<html><body>Blocked by the web filter of Contoso. Contact the help desk.</body></html>")));

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new HttpRegexScraper().GetLatestVersionAsync(Bruno(server)));

        Assert.Contains("HTTP 403 Forbidden", ex.Message);
        Assert.Contains("host 127.0.0.1", ex.Message);
        Assert.Contains("no proxy", ex.Message);
        Assert.Contains("curl exit 0", ex.Message);
        Assert.Contains("content type text/html", ex.Message);
        Assert.Contains("the answer starts \"<html><body>Blocked by the web filter", ex.Message);
        Assert.DoesNotContain('\n', ex.Message);
    }

    [Fact]
    public async Task AProxyThatAsksForASignInShowsStatus407()
    {
        using var server = Serve("repos/usebruno/bruno/releases",
            ("HTTP/1.1 407 Proxy Authentication Required\r\nContent-Type: text/html\r\nProxy-Authenticate: Basic realm=\"corp\"", Encoding.UTF8.GetBytes("<html>Proxy sign-in required</html>")));

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new HttpRegexScraper().GetLatestVersionAsync(Bruno(server)));

        Assert.Contains("The proxy asks for a sign-in (HTTP 407)", ex.Message);
        Assert.Contains("HTTP 407 Proxy Authentication Required", ex.Message);
    }

    [Fact]
    public async Task ACacheThatAnswers304IsNamed()
    {
        using var server = Serve("repos/usebruno/bruno/releases", ("HTTP/1.1 304 Not Modified", []));

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new HttpRegexScraper().GetLatestVersionAsync(Bruno(server)));

        Assert.Contains("304 Not Modified", ex.Message);
    }

    [Fact]
    public async Task AJsonQueryDefinitionShowsTheSameFailureText()
    {
        using var server = Serve("repos/dbeaver/dbeaver/releases", ("HTTP/1.1 403 Forbidden\r\nContent-Type: text/html", Encoding.UTF8.GetBytes("<html>denied</html>")));
        var config = DefinitionFixture.Load("dbeaver.json").VersionScraper;
        config.Url = server.Url("repos/dbeaver/dbeaver/releases/latest");

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new JsonQueryScraper().GetLatestVersionAsync(config));

        Assert.Contains("HTTP 403 Forbidden", ex.Message);
        Assert.Contains("the answer starts \"<html>denied</html>\"", ex.Message);
    }

    [Fact]
    public void ListUrlForRewritesOnlyTheLatestAddress()
    {
        GitHubReleases.IsApiHost = _isApiHost;
        Assert.Equal("https://api.github.com/repos/usebruno/bruno/releases?per_page=30", GitHubReleases.ListUrlFor("https://api.github.com/repos/usebruno/bruno/releases/latest"));
        Assert.Equal("https://api.github.com/repos/cli/cli/releases?per_page=30", GitHubReleases.ListUrlFor("https://API.GitHub.com/repos/cli/cli/releases/latest/"));
        Assert.Null(GitHubReleases.ListUrlFor("https://api.github.com/repos/pwsafe/pwsafe/releases?per_page=30"));
        Assert.Null(GitHubReleases.ListUrlFor("https://api.github.com/repos/rstudio/rstudio/tags?per_page=5"));
        Assert.Null(GitHubReleases.ListUrlFor("https://api.github.com/repos/o/r/contents/"));
        Assert.Null(GitHubReleases.ListUrlFor("https://example.com/repos/o/r/releases/latest"));
        Assert.Null(GitHubReleases.ListUrlFor(null));
    }

    [Fact]
    public void EveryShippedDefinitionThatReadsReleasesLatestResolvesToTheListAddress()
    {
        GitHubReleases.IsApiHost = _isApiHost;
        var folder = Path.Combine(AppContext.BaseDirectory, "Definitions");
        var handled = new List<string>();
        var unhandled = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
        {
            var def = JsonSerializer.Deserialize<AppDefinition>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            var scraper = def?.VersionScraper;
            if (scraper is null || string.IsNullOrEmpty(scraper.Url) || !scraper.Url.Contains("api.github.com", StringComparison.Ordinal)) continue;
            var name = Path.GetFileName(path);
            var list = GitHubReleases.ListUrlFor(scraper.Url);
            if (scraper.Url.Contains("/releases/latest", StringComparison.Ordinal))
            {
                var supported = scraper.Type is "HttpRegex" or "JsonQuery" && !string.IsNullOrWhiteSpace(scraper.Pattern) && !scraper.Pattern.StartsWith("REDIR:", StringComparison.Ordinal);
                var expected = Uri.TryCreate(scraper.Url, UriKind.Absolute, out var uri)
                    ? uri.GetLeftPart(UriPartial.Authority) + uri.AbsolutePath.Replace("/releases/latest", "/releases").TrimEnd('/') + "?per_page=30"
                    : "";
                if (supported && list == expected) handled.Add(name); else unhandled.Add($"{name} ({scraper.Type}, {scraper.Url} -> {list})");
            }
            else Assert.Null(list);
        }

        Assert.Empty(unhandled);
        Assert.True(handled.Count >= 89, $"Only {handled.Count} definitions read releases/latest.");
    }

    [Fact]
    public void TheNamedDefinitionsOfTheReportsAreHandled()
    {
        GitHubReleases.IsApiHost = _isApiHost;
        foreach (var file in new[] { "bruno.json", "githubcli.json", "dbeaver.json" })
            Assert.NotNull(GitHubReleases.ListUrlFor(DefinitionFixture.Load(file).VersionScraper.Url));
        Assert.Null(GitHubReleases.ListUrlFor(DefinitionFixture.Load("rstudio.json").VersionScraper.Url));
    }
}
