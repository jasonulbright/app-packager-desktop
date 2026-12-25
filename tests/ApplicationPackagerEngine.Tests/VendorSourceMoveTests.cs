using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Eclipse Temurin, Foxit PDF Reader, Jabra Direct, RVTools and Raspberry Pi Imager: each definition reads the version and
/// the installer from a source that the vendor serves, shown on text in the form of that source.
/// </summary>
public sealed class VendorSourceMoveTests
{
    private static string? Transform(string raw, string? transform) =>
        typeof(ScraperRegistry).GetMethod("ApplyTransform",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [raw, transform]) as string;

    public static TheoryData<string, string, string, string, string> TemurinLatest => new()
    {
        { "temurin-jdk8-x64.json", "jdk8u514-b01", "OpenJDK8U-jdk_x64_windows_hotspot_8u514b01.msi", "8u514b01", "8.0.514.1" },
        { "temurin-jre8-x64.json", "jdk8u514-b01", "OpenJDK8U-jre_x64_windows_hotspot_8u514b01.msi", "8u514b01", "8.0.514.1" },
        { "temurin-jdk11-x64.json", "jdk-11.0.33.1+1", "OpenJDK11U-jdk_x64_windows_hotspot_11.0.33.1_1.msi", "11.0.33.1_1", "11.0.33.10001" },
        { "temurin-jre11-x64.json", "jdk-11.0.33.1+1", "OpenJDK11U-jre_x64_windows_hotspot_11.0.33.1_1.msi", "11.0.33.1_1", "11.0.33.10001" },
        { "temurin-jdk17-x64.json", "jdk-17.0.21+9", "OpenJDK17U-jdk_x64_windows_hotspot_17.0.21_9.msi", "17.0.21_9", "17.0.21.9" },
        { "temurin-jre17-x64.json", "jdk-17.0.21.1+2", "OpenJDK17U-jre_x64_windows_hotspot_17.0.21.1_2.msi", "17.0.21.1_2", "17.0.21.10002" },
        { "temurin-jdk21-x64.json", "jdk-21.0.13.1+2", "OpenJDK21U-jdk_x64_windows_hotspot_21.0.13.1_2.msi", "21.0.13.1_2", "21.0.13.10002" },
        { "temurin-jre21-x64.json", "jdk-21.0.13+9", "OpenJDK21U-jre_x64_windows_hotspot_21.0.13_9.msi", "21.0.13_9", "21.0.13.9" },
        { "temurin-jdk25-x64.json", "jdk-25+36", "OpenJDK25U-jdk_x64_windows_hotspot_25_36.msi", "25_36", "25.0.0.36" },
        { "temurin-jre25-x64.json", "jdk-25.0.5.1+2", "OpenJDK25U-jre_x64_windows_hotspot_25.0.5.1_2.msi", "25.0.5.1_2", "25.0.5.10002" }
    };

    public static TheoryData<string, string, string, string, string> TemurinLast32Bit => new()
    {
        { "temurin-jdk8-x86.json", "jdk8u472-b08", "OpenJDK8U-jdk_x86-32_windows_hotspot_8u472b08.msi", "8u472b08", "8.0.472.8" },
        { "temurin-jre8-x86.json", "jdk8u472-b08", "OpenJDK8U-jre_x86-32_windows_hotspot_8u472b08.msi", "8u472b08", "8.0.472.8" },
        { "temurin-jdk11-x86.json", "jdk-11.0.29+7", "OpenJDK11U-jdk_x86-32_windows_hotspot_11.0.29_7.msi", "11.0.29_7", "11.0.29.7" },
        { "temurin-jre11-x86.json", "jdk-11.0.29+7", "OpenJDK11U-jre_x86-32_windows_hotspot_11.0.29_7.msi", "11.0.29_7", "11.0.29.7" }
    };

    /// <summary>The asset list of a release page of GitHub: every Windows installer of the release, each with its side files.</summary>
    private static string AssetFragment(string repository, string tag, string wanted)
    {
        var family = wanted[..wanted.IndexOf('-')];
        var version = wanted[(wanted.LastIndexOf("hotspot_", StringComparison.Ordinal) + 8)..^4];
        var folder = $"/{repository}/releases/download/{Uri.EscapeDataString(tag)}";
        var html = new StringBuilder();
        foreach (var kind in new[] { "jdk", "jre" })
        foreach (var arch in new[] { "aarch64", "x64", "x86-32" })
        foreach (var suffix in new[] { ".zip", ".msi.json", ".msi.sha256.txt", ".msi.sig", ".msi" })
            html.Append($"<li><a href=\"{folder}/{family}-{kind}_{arch}_windows_hotspot_{version}{suffix}\" rel=\"nofollow\">file</a></li>\n");
        return html.ToString();
    }

    private static string RepositoryOf(VersionScraperConfig scraper) =>
        Regex.Match(scraper.Url, @"github\.com/(adoptium/temurin\d+-binaries)/").Groups[1].Value;

    [Theory]
    [MemberData(nameof(TemurinLatest))]
    public void TemurinReadsTheNewestReleaseAndItsInstallerFromGitHub(string file, string tag, string asset, string raw, string version)
    {
        var def = DefinitionFixture.Load(file);
        var scraper = def.VersionScraper;
        var repository = RepositoryOf(scraper);

        Assert.Equal("ChainedHttpRegex", scraper.Type);
        Assert.Equal($"https://github.com/{repository}/releases/latest", scraper.Url);
        Assert.False(string.IsNullOrWhiteSpace(scraper.DownloadUrlQuery));
        Assert.Equal(2, scraper.Hops!.Count);

        var releasePage = $"<include-fragment loading=\"lazy\" src=\"https://github.com/{repository}/releases/expanded_assets/{tag}\" >";
        var capture = Regex.Match(releasePage, scraper.Hops[0].Pattern).Groups["capture"].Value;
        Assert.Equal(tag, capture);
        Assert.Equal($"https://github.com/{repository}/releases/expanded_assets/{tag}",
            ChainedHttpRegexScraper.Substitute(scraper.Hops[1].Url!, [capture], null));

        var match = Assert.Single(Regex.Matches(AssetFragment(repository, tag, asset), scraper.Hops[1].Pattern));
        Assert.Equal(raw, match.Groups["version"].Value);
        Assert.Equal($"https://github.com/{repository}/releases/download/{Uri.EscapeDataString(tag)}/{asset}",
            ChainedHttpRegexScraper.ResolveUrl(scraper.Hops[1].Url, match.Groups["url"].Value));
        Assert.Equal(version, Transform(raw, scraper.VersionTransform));
    }

    [Theory]
    [MemberData(nameof(TemurinLast32Bit))]
    public void A32BitTemurinReadsTheLastReleaseThatCarriesA32BitInstaller(string file, string tag, string asset, string raw, string version)
    {
        var scraper = DefinitionFixture.Load(file).VersionScraper;
        var repository = RepositoryOf(scraper);

        Assert.Equal("ChainedHttpRegex", scraper.Type);
        Assert.Equal($"https://github.com/{repository}/releases/expanded_assets/{Uri.EscapeDataString(tag)}", scraper.Url);
        var hop = Assert.Single(scraper.Hops!);
        Assert.True(string.IsNullOrEmpty(hop.Url));

        var match = Assert.Single(Regex.Matches(AssetFragment(repository, tag, asset), hop.Pattern));
        Assert.Equal(raw, match.Groups["version"].Value);
        Assert.EndsWith("/" + asset, match.Groups["url"].Value);
        Assert.Equal(version, Transform(raw, scraper.VersionTransform));
    }

    [Fact]
    public void ATemurinReleaseWithoutTheWindowsInstallerGivesNoMatch()
    {
        var scraper = DefinitionFixture.Load("temurin-jdk21-x64.json").VersionScraper;
        var linuxOnly = "<li><a href=\"/adoptium/temurin21-binaries/releases/download/jdk-21.0.14%2B7/OpenJDK21U-jdk_x64_linux_hotspot_21.0.14_7.tar.gz\">file</a></li>";

        Assert.False(Regex.IsMatch(linuxOnly, scraper.Hops![1].Pattern));
    }

    [Fact]
    public void EveryTemurinDefinitionReadsGitHubAndRequiresAValidSignature()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Definitions"), "temurin-*.json");

        Assert.Equal(14, files.Length);
        foreach (var path in files)
        {
            var def = DefinitionFixture.Load(Path.GetFileName(path));
            Assert.True(def.RequireValidSignature, path);
            Assert.StartsWith("https://github.com/adoptium/", def.VersionScraper.Url);
            Assert.DoesNotContain("api.adoptium.net", File.ReadAllText(path));
            Assert.Equal("", def.DownloadUrl);
        }
    }

    // Foxit PDF Reader

    private const string FoxitPage =
        "<html><head><title>PDF Software</title><meta name=\"viewport\" content=\"width=device-width\"/>" +
        "<meta id=\"__next-page-redirect\" http-equiv=\"refresh\" content=\"1;url=https://cdn01.foxitsoftware.com/product/reader/desktop/win/2026.2.2/FoxitPDFReader202622_L10N_Setup_Prom_x64.exe\"/></head><body></body></html>";

    [Theory]
    [InlineData("<meta http-equiv=\"refresh\" content=\"0; url=https://cdn.host.test/win/2026.2.2/Setup.exe\">", "https://cdn.host.test/win/2026.2.2/Setup.exe")]
    [InlineData("<META CONTENT='5;URL=/files/3.1.4/a.msi' HTTP-EQUIV='Refresh'>", "https://www.host.test/files/3.1.4/a.msi")]
    [InlineData("<meta http-equiv=refresh content=\"0;url='next/b.exe?a=1&amp;b=2'\">", "https://www.host.test/downloads/next/b.exe?a=1&b=2")]
    public void APageRedirectNamesItsTarget(string html, string expected)
    {
        Assert.Equal(expected, HttpRegexScraper.MetaRefreshTarget("<html><head>" + html + "</head></html>", "https://www.host.test/downloads/latest"));
    }

    [Theory]
    [InlineData("<html><head><meta charset=\"utf-8\"><meta name=\"refresh\" content=\"0;url=https://host.test/a\"></head></html>")]
    [InlineData("<html><head><meta http-equiv=\"refresh\" content=\"30\"></head></html>")]
    [InlineData("")]
    public void APageWithoutARedirectNamesNoTarget(string html)
    {
        Assert.Null(HttpRegexScraper.MetaRefreshTarget(html, "https://www.host.test/"));
    }

    [Fact]
    public void FoxitReadsTheVersionFromTheTargetOfThePageRedirect()
    {
        var def = DefinitionFixture.Load("foxitreader.json");
        var pattern = def.VersionScraper.Pattern;
        Assert.StartsWith("REDIR:", pattern);

        var target = HttpRegexScraper.MetaRefreshTarget(FoxitPage, def.VersionScraper.Url);

        Assert.Equal("2026.2.2", HttpRegexScraper.ExtractVersion(target!, pattern["REDIR:".Length..], false));
        Assert.Null(HttpRegexScraper.ExtractVersion(def.VersionScraper.Url, pattern["REDIR:".Length..], false));
    }

    [Fact]
    public async Task ARedirectPatternFollowsAPageRedirectWhenTheServerSendsNoHttpRedirect()
    {
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]> { ["latest"] = Encoding.UTF8.GetBytes(FoxitPage) });
        var config = new VersionScraperConfig { Type = "HttpRegex", Url = server.Url("latest"), Pattern = DefinitionFixture.Load("foxitreader.json").VersionScraper.Pattern };

        Assert.Equal("2026.2.2", await new HttpRegexScraper().GetLatestVersionAsync(config));
    }

    [Fact]
    public async Task ARedirectPatternStillReadsTheAddressOfAnHttpRedirect()
    {
        using var server = new LoopbackFileServer(
            new Dictionary<string, byte[]> { ["win/2026.3.1/Setup.exe"] = "MZ"u8.ToArray() },
            new Dictionary<string, (string, byte[])> { ["latest"] = ("HTTP/1.1 302 Found\r\nLocation: /win/2026.3.1/Setup.exe", []) });
        var config = new VersionScraperConfig { Type = "HttpRegex", Url = server.Url("latest"), Pattern = @"REDIR:/(\d{4}\.\d+\.\d+)/" };

        Assert.Equal("2026.3.1", await new HttpRegexScraper().GetLatestVersionAsync(config));
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task ARedirectPatternReadsNoPageAtAnAddressThatAnHttpRedirectLedTo()
    {
        using var server = new LoopbackFileServer(
            new Dictionary<string, byte[]> { ["win/next/Setup.exe"] = Encoding.UTF8.GetBytes(FoxitPage) },
            new Dictionary<string, (string, byte[])> { ["latest"] = ("HTTP/1.1 302 Found\r\nLocation: /win/next/Setup.exe", []) });
        var config = new VersionScraperConfig { Type = "HttpRegex", Url = server.Url("latest"), Pattern = @"REDIR:/(\d{4}\.\d+\.\d+)/" };

        Assert.Null(await new HttpRegexScraper().GetLatestVersionAsync(config));
        Assert.Equal(2, server.Requests.Count);
    }

    [Theory]
    [InlineData("https://www.host.test/downloads/latest/?product=Reader&platform=Windows", true)]
    [InlineData("<https://www.host.test/downloads/latest/?product=Reader&platform=Windows", true)]
    [InlineData("HTTPS://WWW.HOST.TEST/downloads/latest/?product=Reader&platform=Windows\n", true)]
    [InlineData("https://www.host.test/Downloads/latest/?product=Reader&platform=Windows", false)]
    [InlineData("https://www.host.test/downloads/latest/?product=reader&platform=Windows", false)]
    [InlineData("https://cdn.host.test/win/2026.2.2/Setup.exe", false)]
    [InlineData("Mhttps://cdn.host.test/win/2026.2.2/Setup.exe", false)]
    [InlineData("https://www.host.test/downloads/latest/?product=Editor&platform=Windows", false)]
    [InlineData("", false)]
    public void TheRedirectOutputNamesTheRequestedAddressWithOrWithoutOneBodyByte(string output, bool same)
    {
        Assert.Equal(same, HttpRegexScraper.SameAddress(output, "https://www.host.test/downloads/latest/?product=Reader&platform=Windows"));
    }

    // Jabra Direct

    private const string JabraFeed =
        "{ \"WindowsVersion\": \"8.5.32302\", \"WindowsReleaseNotes\": \"https://www.jabra.com/support/release-notes/release-note-jabra-direct\", " +
        "\"WindowsDownload\": \"https://jabraxpressonlineprod.blob.core.windows.net/jdo/JabraDirectSetup.exe\", \"MacVersion\": \"8.5.32301\", " +
        "\"MacDownload\": \"https://jabraxpressonlineprod.blob.core.windows.net/jdo/JabraDirectSetup.dmg\", " +
        "\"WindowsSHA256\": \"33A9833125C2F60D864CC7B05FB80F6C8DC1588A99C095C4C08C95B1D5922EE7\", " +
        "\"MacSHA256\": \"0A6FBC04F44452B681E04B55CF7B4D6151E11447D74C92A756DFAA98D1465523\" }";

    [Fact]
    public void JabraReadsVersionAndInstallerFromTheUpdateFeedOfTheDownloadHost()
    {
        var def = DefinitionFixture.Load("jabradirect.json");
        var scraper = def.VersionScraper;
        using var feed = JsonDocument.Parse(JabraFeed);

        Assert.Equal("JsonQuery", scraper.Type);
        Assert.Equal(new Uri(def.DownloadUrl).Host, new Uri(scraper.Url).Host);
        Assert.Equal("8.5.32302", JsonQueryScraper.EvaluateQuery(feed.RootElement, scraper.Pattern));
        Assert.Equal(def.DownloadUrl, JsonQueryScraper.EvaluateQuery(feed.RootElement, scraper.DownloadUrlQuery!));
        // The feed states one SHA-256, of the newest release only. A stage of an earlier version from the cache must not be compared with it.
        Assert.Null(scraper.PayloadHashQuery);
        Assert.Equal("{version}", def.ExpectedPayloadVersion);
    }

    // RVTools

    private static Func<string, CancellationToken, Task<bool>> Serves(List<string> probed, params string[] versions) => (url, _) =>
    {
        probed.Add(url);
        return Task.FromResult(versions.Any(v => url == $"https://host.test/rvtools{v}.msi"));
    };

    [Fact]
    public async Task TheVersionWalkGoesOnFromAFloorThatTheHostWithdrew()
    {
        var probed = new List<string>();

        Assert.Equal("4.8.2", await HeadProbeScraper.WalkVersionAsync("https://host.test/rvtools{version}.msi", "4.8.1", 12, Serves(probed, "4.8.2")));
        Assert.Equal("https://host.test/rvtools4.8.1.msi", probed[0]);
    }

    [Fact]
    public async Task TheVersionWalkTakesEachNextReleaseThatTheHostServes()
    {
        Assert.Equal("5.0.1", await HeadProbeScraper.WalkVersionAsync("https://host.test/rvtools{version}.msi", "4.8.2", 12,
            Serves([], "4.8.2", "4.8.3", "4.9.1", "5.0.1")));
        Assert.Equal("4.8.2", await HeadProbeScraper.WalkVersionAsync("https://host.test/rvtools{version}.msi", "4.8.2", 12, Serves([], "4.8.2")));
        Assert.Equal("4.8.3", await HeadProbeScraper.WalkVersionAsync("https://host.test/rvtools{version}.msi", "4.8.2", 1, Serves([], "4.8.2", "4.8.3", "4.8.4")));
    }

    [Fact]
    public async Task TheVersionWalkGivesNoVersionWhenTheHostServesNeitherTheFloorNorARelease()
    {
        var probed = new List<string>();

        Assert.Null(await HeadProbeScraper.WalkVersionAsync("https://host.test/rvtools{version}.msi", "4.8.1", 12, Serves(probed)));
        Assert.Equal(5, probed.Count);
        Assert.Null(await HeadProbeScraper.WalkVersionAsync("https://host.test/rvtools{version}.msi", "4.8", 12, Serves([], "4.8.1")));
    }

    // Raspberry Pi Imager

    private static string ImagerRelease(string tag, bool prerelease, string published, params string[] assets) =>
        $"{{\"tag_name\": \"{tag}\", \"draft\": false, \"prerelease\": {(prerelease ? "true" : "false")}, \"published_at\": \"{published}\", \"assets\": [" +
        string.Join(",", assets.Select(a => $"{{\"name\": \"{a}\", \"browser_download_url\": \"https://github.com/raspberrypi/rpi-imager/releases/download/{tag}/{a}\"}}")) + "]}";

    [Theory]
    [InlineData("v2.1.0", "imager_2.1.0.exe", "2.1.0")]
    [InlineData("v2.0.12", "imager-v2.0.12.exe", "2.0.12")]
    [InlineData("v1.9.6", "imager-1.9.6.exe", "1.9.6")]
    public void RaspberryPiImagerReadsVersionAndInstallerFromTheInstallerAsset(string tag, string installer, string version)
    {
        var scraper = DefinitionFixture.Load("rpiimager.json").VersionScraper;
        var release = ImagerRelease(tag, false, "2026-12-14T10:00:00Z", $"imager-cli_{version}_amd64.AppImage", $"imager_{version}.dmg", installer,
            installer + ".cdx.json", installer + ".spdx.json", $"rpi-imager_{version}-1_amd64.deb");

        Assert.Equal(version, HttpRegexScraper.ExtractVersion(release, scraper.Pattern, scraper.SelectHighestVersion));
        var url = Regex.Match(release, scraper.DownloadUrlQuery!.Replace("{version}", Regex.Escape(version)));
        Assert.Equal($"https://github.com/raspberrypi/rpi-imager/releases/download/{tag}/{installer}", url.Groups[1].Value);
    }

    [Fact]
    public void RaspberryPiImagerTakesTheNewestPublishedReleaseThatCarriesTheWindowsInstaller()
    {
        var scraper = DefinitionFixture.Load("rpiimager.json").VersionScraper;
        var list = "[" + string.Join(",",
            ImagerRelease("v2.2.0", false, "2027-01-20T10:00:00Z", "imager_2.2.0.dmg", "rpi-imager_2.2.0-1_amd64.deb"),
            ImagerRelease("v2.1.1-rc1", true, "2027-01-10T10:00:00Z", "imager_2.1.1-rc1.exe"),
            ImagerRelease("v2.1.0", false, "2026-12-14T10:00:00Z", "imager_2.1.0.exe", "imager_2.1.0.exe.cdx.json"),
            ImagerRelease("v2.0.12", false, "2026-10-08T10:00:00Z", "imager-v2.0.12.exe")) + "]";

        var chosen = GitHubReleases.ChooseText(list, scraper.Url, GitHubReleases.PatternVersion(scraper.Pattern, scraper.SelectHighestVersion));

        Assert.Equal("2.1.0", HttpRegexScraper.ExtractVersion(chosen, scraper.Pattern, scraper.SelectHighestVersion));
        Assert.Contains("\"tag_name\": \"v2.1.0\"", chosen);
    }
}
