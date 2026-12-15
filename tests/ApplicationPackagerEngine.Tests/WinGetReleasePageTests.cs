using System.Text;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The App Installer release without api.github.com. The loopback server stands in for both hosts.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class WinGetReleasePageTests : IDisposable
{
    private const string Api = "repos/microsoft/winget-cli/releases";
    private const string Web = "microsoft/winget-cli/releases";
    private const string Bundle = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle";
    private const string Deps = "DesktopAppInstaller_Dependencies.zip";
    private const string License = "e53e159d00e04f729cc2180cffd1c02e_License1.xml";
    private static readonly string Hash = new('a', 64);

    private readonly Func<Uri, bool> _isApiHost = GitHubReleases.IsApiHost;
    private readonly string _webBase = WinGetReleasePage.WebBase;
    private readonly Func<bool> _chosen = WindowsProxy.UserChoseProxy;

    public WinGetReleasePageTests()
    {
        GitHubReleases.IsApiHost = uri => uri.IsLoopback && uri.AbsolutePath.StartsWith("/repos/", StringComparison.Ordinal);
        WindowsProxy.UserChoseProxy = () => false;
    }

    public void Dispose()
    {
        GitHubReleases.IsApiHost = _isApiHost;
        WinGetReleasePage.WebBase = _webBase;
        WindowsProxy.UserChoseProxy = _chosen;
    }

    private static string Item(string name, bool digest = true) =>
        $"<li class=\"Box-row\">\n<a href=\"/{Web}/download/v1.30.320/{name}\">{name}</a>\n{(digest ? $"<span>sha256:{Hash}</span>" : "")}\n</li>";

    /// <summary>A server whose API answers with <paramref name="apiStatus"/> and whose web pages hold the release.</summary>
    private static LoopbackFileServer Serve(string apiStatus, string apiBody, bool web = true, bool depsDigest = true)
    {
        LoopbackFileServer? server = null;
        var responses = new Dictionary<string, (string, byte[])>
        {
            [Api] = (apiStatus, Encoding.UTF8.GetBytes(apiBody)),
            [Api + "/latest"] = (apiStatus, Encoding.UTF8.GetBytes(apiBody))
        };
        var files = new Dictionary<string, byte[]>();
        server = new LoopbackFileServer(files, responses);
        if (web)
        {
            responses[Web + "/latest"] = ($"HTTP/1.1 302 Found\r\nLocation: {server.Url(Web + "/tag/v1.30.320")}", []);
            files[Web + "/expanded_assets/v1.30.320"] = Encoding.UTF8.GetBytes(
                "<ul>\n" + Item(Bundle) + Item(Deps, depsDigest) + Item(License) + "\n</ul>");
        }
        WinGetReleasePage.WebBase = server.BaseUrl;
        return server;
    }

    private static Task<CurlFetch.Result> Get(LoopbackFileServer server, string path) =>
        CurlFetch.GetAsync(["-L", "--silent", "--show-error", "--max-time", "20"], server.Url(path), TimeSpan.FromSeconds(25), CancellationToken.None);

    [Theory]
    [InlineData("HTTP/1.1 403 Forbidden\r\nx-ratelimit-remaining: 0\r\nx-github-request-id: 1", "{\"message\":\"API rate limit exceeded\"}")]
    [InlineData("HTTP/1.1 503 Service Unavailable", "")]
    [InlineData("HTTP/1.1 200 OK", "<html>Access denied</html>")]
    public async Task TheDefinitionReadsVersionHashesAndLicenseLinkFromTheReleasePage(string status, string body)
    {
        using var server = Serve(status, body);
        var def = DefinitionFixture.Load("appinstaller.json");

        var fetched = await Get(server, Api + "/latest");

        Assert.Null(fetched.Failure);
        var feed = fetched.Content!;
        Assert.Equal("1.30.320", HttpRegexScraper.ExtractVersion(feed, def.VersionScraper.Pattern, def.VersionScraper.SelectHighestVersion));
        Assert.Equal(Hash, StagingService.ExtractFeedHash(feed, def.VersionScraper, "1.30.320"));
        foreach (var extra in def.ExtraFiles!)
            Assert.Matches(extra.HashQuery!, feed);
        var license = def.ExtraFiles!.Single(extra => extra.DownloadUrlQuery is not null);
        Assert.Equal($"https://github.com/{Web}/download/v1.30.320/{License}",
            System.Text.RegularExpressions.Regex.Match(feed, license.DownloadUrlQuery!).Groups["url"].Value);
    }

    [Fact]
    public async Task TheListAddressGetsAList()
    {
        using var server = Serve("HTTP/1.1 503 Service Unavailable", "");

        var fetched = await Get(server, Api);

        using var list = GitHubReleases.ParseList(fetched.Content!, server.Url(Api));
        Assert.Equal("v1.30.320", list.RootElement[0].GetProperty("tag_name").GetString());
    }

    [Fact]
    public async Task AnAssetWithoutADigestIsNotListedWithTheDigestOfAnother()
    {
        using var server = Serve("HTTP/1.1 503 Service Unavailable", "", depsDigest: false);

        var fetched = await Get(server, Api + "/latest");

        Assert.DoesNotContain(Deps, fetched.Content);
    }

    [Fact]
    public async Task NoAnswerFromEitherHostGivesTheFixedText()
    {
        using var server = Serve("HTTP/1.1 503 Service Unavailable", "", web: false);

        var fetched = await Get(server, Api + "/latest");

        Assert.Null(fetched.Content);
        Assert.EndsWith(WinGetReleasePage.NoPathText, fetched.Failure);
    }

    [Fact]
    public async Task ARateLimitOfBothHostsKeepsTheMessageOfTheApi()
    {
        const string limit = "HTTP/1.1 429 Too Many Requests\r\nretry-after: 60\r\nx-github-request-id: 1";
        var responses = new Dictionary<string, (string, byte[])> { [Api + "/latest"] = (limit, []), [Web + "/latest"] = (limit, []) };
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>(), responses);
        WinGetReleasePage.WebBase = server.BaseUrl;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Get(server, Api + "/latest"));

        Assert.Contains(Api, error.Message);
        Assert.EndsWith(WinGetReleasePage.NoPathText, error.Message);
    }

    [Fact]
    public void OnlyTheWinGetReleasesHaveASecondSource()
    {
        GitHubReleases.IsApiHost = _isApiHost;
        Assert.True(WinGetReleasePage.AppliesTo("https://api.github.com/repos/microsoft/winget-cli/releases?per_page=30"));
        Assert.True(WinGetReleasePage.AppliesTo("https://api.github.com/repos/microsoft/winget-cli/releases/latest"));
        Assert.False(WinGetReleasePage.AppliesTo("https://api.github.com/repos/cli/cli/releases/latest"));
        Assert.False(WinGetReleasePage.AppliesTo("https://api.github.com/repos/microsoft/winget-cli/releases/tags/v1.0.0"));
    }
}
