using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

[Collection(ProcessEnvironmentCollection.Name)]
public sealed class WindowsProxyTests : IDisposable
{
    private readonly Func<Uri, Uri?> _resolve = WindowsProxy.Resolve;
    private readonly Func<bool> _chosen = WindowsProxy.UserChoseProxy;

    public void Dispose()
    {
        WindowsProxy.Resolve = _resolve;
        WindowsProxy.UserChoseProxy = _chosen;
    }

    private static void Use(string? proxy, bool userChose = false)
    {
        WindowsProxy.Resolve = _ => proxy is null ? null : new Uri(proxy);
        WindowsProxy.UserChoseProxy = () => userChose;
    }

    [Fact]
    public void TheWindowsProxyGoesToCurlWithNoSignIn()
    {
        Use("http://proxy.example:8080/");
        Assert.Equal(["--proxy", "http://proxy.example:8080"], WindowsProxy.ArgumentsFor("https://api.github.com/rate_limit", []));
        var start = CurlProcess.BuildStartInfo(["--silent"], "https://api.github.com/rate_limit", readConfigFromStdin: false);
        Assert.Contains("--proxy", start.ArgumentList);
        Assert.Equal("https://api.github.com/rate_limit", start.ArgumentList[^1]);
    }

    [Theory]
    [InlineData(null, false, "https://api.github.com/rate_limit")]
    [InlineData("http://proxy.example:8080", true, "https://api.github.com/rate_limit")]
    [InlineData("http://proxy.example:8080", false, "http://127.0.0.1:5000/file")]
    public void NoProxyOptionForADirectAddressAUserChoiceOrLoopback(string? proxy, bool userChose, string url)
    {
        Use(proxy, userChose);
        Assert.Empty(WindowsProxy.ArgumentsFor(url, []));
    }

    [Fact]
    public void AProxyOptionOfTheCallerStays()
    {
        Use("http://proxy.example:8080");
        Assert.Empty(WindowsProxy.ArgumentsFor("https://api.github.com/", ["--proxy", "http://other.example:1"]));
    }

    [Fact]
    public void TheCurlErrorTextShowsNoProxyPassword() =>
        Assert.DoesNotContain("pa/ss", GitHubApiStatusService.CurlFailure(5, "curl: (5) Unsupported proxy syntax in 'http://user:pa/ss@proxy:8080'"));

    [Fact]
    public void AFailedStatusRequestSaysWhatCurlSaid()
    {
        Assert.Equal("api.github.com could not be reached. curl: (5) Could not resolve proxy: proxy.example",
            GitHubApiStatusService.CurlFailure(5, "curl: (5) Could not resolve proxy: proxy.example\r\n"));
        Assert.Equal("api.github.com could not be reached. curl ended with exit code 35.", GitHubApiStatusService.CurlFailure(35, ""));
    }
}
