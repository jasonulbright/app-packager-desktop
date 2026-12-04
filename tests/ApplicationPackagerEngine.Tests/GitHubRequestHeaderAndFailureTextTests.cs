using System.Text;
using System.Text.Json;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services.VendorImport;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The headers that go to api.github.com, the text of a failed version lookup, and the setting that sends curl through the Windows proxy.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class GitHubRequestHeaderAndFailureTextTests : IDisposable
{
    private readonly Func<Uri, bool> _isApiHost = GitHubReleases.IsApiHost;
    private readonly Func<string> _version = GitHubApiHeaders.Version;
    private readonly Func<Uri, Uri?> _resolve = WindowsProxy.Resolve;
    private readonly Func<bool> _chosen = WindowsProxy.UserChoseProxy;
    private readonly Func<bool> _enabled = WindowsProxy.Enabled;
    private readonly string? _httpsProxy = Environment.GetEnvironmentVariable("HTTPS_PROXY");

    public GitHubRequestHeaderAndFailureTextTests() => GitHubApiHeaders.Version = () => "9.8.7";

    public void Dispose()
    {
        GitHubReleases.IsApiHost = _isApiHost;
        GitHubApiHeaders.Version = _version;
        WindowsProxy.Resolve = _resolve;
        WindowsProxy.UserChoseProxy = _chosen;
        WindowsProxy.Enabled = _enabled;
        Environment.SetEnvironmentVariable("HTTPS_PROXY", _httpsProxy);
    }

    private static List<string> Headers(System.Diagnostics.ProcessStartInfo start)
    {
        var list = start.ArgumentList.ToList();
        return list.Where((_, i) => i > 0 && list[i - 1] is "-H" or "--header").ToList();
    }

    [Fact]
    public void ARequestToTheGitHubApiNamesTheProgramAndAsksForAFreshAnswer()
    {
        var start = CurlProcess.BuildStartInfo(["-L", "--silent", "-A", "Mozilla/5.0 Chrome/130.0.0.0"], "https://api.github.com/repos/o/r/releases?per_page=30", readConfigFromStdin: false);
        var arguments = start.ArgumentList.ToList();

        Assert.Equal("AppPackagerDesktop/9.8.7", arguments[arguments.IndexOf("-A") + 1]);
        Assert.Single(arguments, "-A");
        Assert.DoesNotContain("Chrome", string.Join(' ', arguments));
        Assert.Equal(
            ["Accept: application/vnd.github+json", "X-GitHub-Api-Version: 2022-11-28", "Cache-Control: no-cache", "Pragma: no-cache"],
            Headers(start));
        Assert.DoesNotContain(arguments, a => a.Contains("Authorization", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ARequestToAnotherHostKeepsItsHeaders()
    {
        var start = CurlProcess.BuildStartInfo(["-L", "-A", "Mozilla/5.0 Chrome/130.0.0.0", "-H", "Accept: text/html"], "https://download.example.com/app.json", readConfigFromStdin: false);
        var arguments = start.ArgumentList.ToList();

        Assert.Equal("Mozilla/5.0 Chrome/130.0.0.0", arguments[arguments.IndexOf("-A") + 1]);
        Assert.Equal(["Accept: text/html"], Headers(start));
        Assert.DoesNotContain("Cache-Control: no-cache", arguments);
    }

    [Fact]
    public void AHeaderOfTheDefinitionIsNotReplaced()
    {
        var start = CurlProcess.BuildStartInfo(["-H", "Accept: application/octet-stream", "-H", "User-Agent: custom/1"], "https://api.github.com/repos/o/r/releases/assets/1", readConfigFromStdin: false);

        var headers = Headers(start);
        Assert.Contains("Accept: application/octet-stream", headers);
        Assert.DoesNotContain("Accept: application/vnd.github+json", headers);
        Assert.Contains("User-Agent: custom/1", headers);
        Assert.DoesNotContain("-A", start.ArgumentList);
    }

    [Fact]
    public async Task TheRequestThatReachesTheServerCarriesTheHonestHeaders()
    {
        GitHubReleases.IsApiHost = uri => uri.IsLoopback;
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]> { ["repos/o/r/releases"] = Encoding.UTF8.GetBytes("""[{"tag_name":"v1.2.3","draft":false,"prerelease":false,"published_at":"2026-12-01T00:00:00Z"}]""") });
        var config = new VersionScraperConfig { Type = "HttpRegex", Url = server.Url("repos/o/r/releases/latest"), Pattern = "\"tag_name\":\\s*\"v([\\d.]+)\"" };

        Assert.Equal("1.2.3", await new HttpRegexScraper().GetLatestVersionAsync(config));

        var head = Assert.Single(server.Requests);
        Assert.Contains("User-Agent: AppPackagerDesktop/9.8.7", head);
        Assert.DoesNotContain("Chrome", head);
        Assert.Contains("Accept: application/vnd.github+json", head);
        Assert.Contains("X-GitHub-Api-Version: 2022-11-28", head);
        Assert.Contains("Cache-Control: no-cache", head);
        Assert.Contains("Pragma: no-cache", head);
        Assert.DoesNotContain("Authorization", head, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AVendorHostKeepsTheBrowserUserAgentAndSendsNoCacheHeaders()
    {
        GitHubReleases.IsApiHost = _ => false;
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]> { ["version"] = Encoding.UTF8.GetBytes("v4.5.6") });
        var config = new VersionScraperConfig { Type = "HttpRegex", Url = server.Url("version"), Pattern = "v([\\d.]+)" };

        Assert.Equal("4.5.6", await new HttpRegexScraper().GetLatestVersionAsync(config));

        var head = Assert.Single(server.Requests);
        Assert.Contains("Chrome/130", head);
        Assert.DoesNotContain("Cache-Control", head);
        Assert.DoesNotContain("Pragma", head);
    }

    // The text of a failed lookup

    [Theory]
    [InlineData(3, "The address is malformed")]
    [InlineData(5, "The proxy name could not be resolved")]
    [InlineData(6, "The host name could not be resolved")]
    [InlineData(7, "The connection to the server or the proxy failed")]
    [InlineData(28, "The request timed out")]
    [InlineData(35, "The TLS handshake failed")]
    [InlineData(60, "The certificate is not trusted")]
    public void EachCurlExitCodeHasAPlainSentenceWithTheSameFacts(int exit, string sentence)
    {
        var text = FetchFailure.Describe(new FetchFailure.Response("https://api.github.com/repos/o/r/releases?per_page=30", exit, $"curl: ({exit}) said something", "", null, "proxy proxy.corp.example:8080"));

        Assert.StartsWith(sentence, text);
        Assert.Contains("host api.github.com", text);
        Assert.Contains("no HTTP answer", text);
        Assert.Contains("proxy proxy.corp.example:8080", text);
        Assert.Contains($"curl exit {exit}", text);
        Assert.Contains($"curl said \"curl: ({exit}) said something\"", text);
        AssertOneAsciiLine(text);
    }

    [Theory]
    [InlineData(7, 403, "The proxy refused the connection to the server (HTTP 403).")]
    [InlineData(56, 407, "The proxy asks for a sign-in (HTTP 407).")]
    public void AProxyThatRefusesTheTunnelIsNamedByItsStatus(int exit, int status, string sentence)
    {
        var headers = $"HTTP/1.1 {status} Refused\r\nContent-Type: text/html\r\n\r\n";
        var text = FetchFailure.Describe(new FetchFailure.Response("https://api.github.com/x", exit, $"curl: ({exit}) CONNECT tunnel failed, response {status}",
            headers, null, "proxy proxy.corp.example:8080"));

        Assert.StartsWith(sentence, text);
        Assert.Contains($"curl exit {exit}", text);
        Assert.Contains("proxy proxy.corp.example:8080", text);
        AssertOneAsciiLine(text);
    }

    [Fact]
    public void ThePreviewOfAnAnswerThatIsNotJsonHasAtMost120CharactersAndNoSecret()
    {
        var body = "<html>Authorization: Bearer ghp_SECRETSECRET " + new string('x', 300) + "</html>";
        var text = FetchFailure.Describe(new FetchFailure.Response("https://api.github.com/x", 0, "", "HTTP/1.1 403 Forbidden\r\nContent-Type: text/html\r\nx-ratelimit-remaining: 0\r\n\r\n", body, ""));

        var start = text[(text.IndexOf("the answer starts \"", StringComparison.Ordinal) + 19)..];
        start = start[..start.IndexOf('"')];
        Assert.Equal(120, start.Length);
        Assert.DoesNotContain("SECRET", text);
        Assert.Contains("HTTP 403 Forbidden", text);
        Assert.Contains("content type text/html", text);
        Assert.Contains("x-ratelimit-remaining 0", text);
        AssertOneAsciiLine(text);
    }

    [Fact]
    public void ARegisteredSecretAndANonAsciiCharacterNeverReachTheText()
    {
        SecretRedactor.Register("hunter2-secret-value");
        var text = FetchFailure.Describe(new FetchFailure.Response("https://x.example/", 0, "", "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\n\r\n", "<p>caf\u00e9 hunter2-secret-value</p>", ""), emptyAnswer: false);

        Assert.DoesNotContain("hunter2-secret-value", text);
        Assert.DoesNotContain("\u00e9", text);
        AssertOneAsciiLine(text);
    }

    [Fact]
    public void AJsonAnswerIsNotEchoed()
    {
        var text = FetchFailure.Describe(new FetchFailure.Response("https://api.github.com/x", 0, "", "HTTP/1.1 404 Not Found\r\nContent-Type: application/json\r\n\r\n", """{"message":"Not Found"}""", ""));

        Assert.StartsWith("The address was not found (HTTP 404).", text);
        Assert.DoesNotContain("the answer starts", text);
    }

    [Fact]
    public void ASuccessfulAnswerHasNoFailureText()
    {
        Assert.Null(FetchFailure.FailureOf(new FetchFailure.Response("https://x.example/", 0, "", "HTTP/1.1 200 OK\r\n\r\n", "body", "")));
        Assert.NotNull(FetchFailure.FailureOf(new FetchFailure.Response("https://x.example/", 0, "", "HTTP/1.1 200 OK\r\n\r\n", " ", "")));
    }

    [Fact]
    public void OnlyTheLastResponseAfterAProxyTunnelDecides()
    {
        const string headers = "HTTP/1.1 200 Connection established\r\n\r\nHTTP/2 403\r\ncontent-type: text/html\r\n\r\n";
        Assert.Equal(403, FetchFailure.StatusOf(headers));
    }

    [Fact]
    public void TheProxyIsNamedWithoutACredential()
    {
        WindowsProxy.UserChoseProxy = () => false;
        Assert.Equal("proxy proxy.corp.example:8080", FetchFailure.ProxyUsed(["--silent", "--proxy", "http://user:secret@proxy.corp.example:8080"], "https://api.github.com/x"));
        Assert.DoesNotContain("secret", FetchFailure.ProxyUsed(["--proxy", "http://user:pa/ss@proxy.corp.example:8080"], "https://api.github.com/x"));
        Assert.Equal("", FetchFailure.ProxyUsed(["--silent"], "https://api.github.com/x"));
    }

    [Fact]
    public void AProxyVariableIsNamedWithItsVariable()
    {
        WindowsProxy.UserChoseProxy = () => true;
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://user:secret@proxy.env.example:3128");

        var text = FetchFailure.ProxyUsed(["--silent"], "https://api.github.com/x");

        Assert.Equal("proxy proxy.env.example:3128 (from HTTPS_PROXY)", text);
    }

    [Fact]
    public async Task ARefusedConnectionNamesTheHostAndTheCurlExit()
    {
        string url;
        using (var server = new LoopbackFileServer(new Dictionary<string, byte[]>())) url = server.Url("download");
        var config = new VersionScraperConfig { Type = "HttpRegex", Url = url, Pattern = "(\\d+)" };

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new HttpRegexScraper().GetLatestVersionAsync(config));

        Assert.StartsWith("The connection to the server or the proxy failed", ex.Message);
        Assert.Contains("host 127.0.0.1", ex.Message);
        Assert.Contains("curl exit 7", ex.Message);
        Assert.DoesNotContain("Failed to fetch", ex.Message);
        AssertOneAsciiLine(ex.Message);
    }

    // The proxy setting

    [Fact]
    public void WithTheSettingOffNoWindowsProxyGoesToCurl()
    {
        WindowsProxy.Resolve = _ => new Uri("http://proxy.example:8080");
        WindowsProxy.UserChoseProxy = () => false;

        WindowsProxy.Enabled = () => true;
        Assert.Equal(["--proxy", "http://proxy.example:8080"], WindowsProxy.ArgumentsFor("https://api.github.com/rate_limit", []));

        WindowsProxy.Enabled = () => false;
        Assert.Empty(WindowsProxy.ArgumentsFor("https://api.github.com/rate_limit", []));
        Assert.DoesNotContain("--proxy", CurlProcess.BuildStartInfo(["--silent"], "https://api.github.com/rate_limit", readConfigFromStdin: false).ArgumentList);
    }

    [Fact]
    public void AProxyOfTheUserStillWinsWithTheSettingOn()
    {
        WindowsProxy.Resolve = _ => new Uri("http://proxy.example:8080");
        WindowsProxy.UserChoseProxy = () => true;
        WindowsProxy.Enabled = () => true;

        Assert.Empty(WindowsProxy.ArgumentsFor("https://api.github.com/rate_limit", []));
    }

    [Fact]
    public void TheSettingIsOnByDefaultAndIsStored()
    {
        var settings = JsonSerializer.Deserialize<ApplicationPackagerUI.Models.AppSettings>("{}")!;
        Assert.True(settings.UseWindowsProxy);
        Assert.False(JsonSerializer.Deserialize<ApplicationPackagerUI.Models.AppSettings>("""{"UseWindowsProxy":false}""")!.UseWindowsProxy);
    }

    private static void AssertOneAsciiLine(string text)
    {
        Assert.DoesNotContain('\r', text);
        Assert.DoesNotContain('\n', text);
        Assert.All(text, c => Assert.True(c is >= ' ' and < (char)127, $"Character {(int)c} is not printable ASCII."));
    }
}
