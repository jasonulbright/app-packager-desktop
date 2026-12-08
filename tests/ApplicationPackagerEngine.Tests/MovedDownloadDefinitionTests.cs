using System.Text;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Definitions whose vendor renamed a release file or moved a listing, and definitions that picked an older release.
/// </summary>
public sealed class MovedDownloadDefinitionTests
{
    [Theory]
    [InlineData("keepassxc.json", "\"name\": \"KeePassXC-2.8.0-x64.msi\"", "2.8.0")]
    [InlineData("keepassxc.json", "\"name\": \"KeePassXC-2.7.12-Win64.msi\"", "2.7.12")]
    [InlineData("keepassxc.json", "\"name\": \"KeePassXC-2.8.0-ARM64.msi\"", null)]
    [InlineData("keepassxc.json", "\"name\": \"KeePassXC-2.7.12-Win64-LegacyWindows.msi\"", null)]
    [InlineData("networkmanager.json", "\"name\": \"NETworkManager_2026.11.15.0_Setup_win-x64.msi\"", "2026.11.15.0")]
    [InlineData("networkmanager.json", "\"name\": \"NETworkManager_2026.7.16.0_Setup.msi\"", "2026.7.16.0")]
    [InlineData("networkmanager.json", "\"name\": \"NETworkManager_2026.11.15.0_Setup_win-arm64.msi\"", null)]
    [InlineData("yubicoauthenticator.json", "\"name\": \"yubico-authenticator-7.5.1-win-x64.msi\"", "7.5.1")]
    [InlineData("yubicoauthenticator.json", "\"name\": \"yubico-authenticator-7.4.2-win64.msi\"", "7.4.2")]
    [InlineData("yubicoauthenticator.json", "\"name\": \"yubico-authenticator-7.5.1-win-arm64.msi\"", null)]
    [InlineData("freecad.json", "\"name\": \"FreeCAD_26.3-Windows-x86_64-installer.exe\"", "26.3")]
    [InlineData("freecad.json", "\"name\": \"FreeCAD_1.0.2-Windows-x86_64-installer.exe\"", "1.0.2")]
    [InlineData("freecad.json", "\"name\": \"FreeCAD_26.3rc3-Windows-x86_64-installer.exe\"", null)]
    [InlineData("powertoys.json", "\"tag_name\": \"v0.102.3290\"", "0.102.3290")]
    [InlineData("webstorm.json", "\"version\":\"2026.3.0.1\"", "2026.3.0.1")]
    public void TheVersionPatternReadsTheCurrentFileName(string file, string release, string? expected)
    {
        var match = Regex.Match(release, DefinitionFixture.Load(file).VersionScraper.Pattern);

        Assert.Equal(expected, match.Success ? match.Groups[1].Value : null);
    }

    [Theory]
    [InlineData("powertoys.json", "0.102.3290", "https://github.com/x/releases/download/v0.102.3290/PowerToysSetup-0.102.3290.0-x64.exe")]
    [InlineData("keepassxc.json", "2.8.0", "https://github.com/x/releases/download/2.8.0/KeePassXC-2.8.0-x64.msi")]
    [InlineData("networkmanager.json", "2026.11.15.0", "https://github.com/x/releases/download/2026.11.15.0/NETworkManager_2026.11.15.0_Setup_win-x64.msi")]
    public void TheDownloadAddressIsReadFromTheRelease(string file, string version, string address)
    {
        var query = DefinitionFixture.Load(file).VersionScraper.DownloadUrlQuery!.Replace("{version}", Regex.Escape(version));
        var release = "\"browser_download_url\": \"https://github.com/x/releases/download/v/PowerToysUserSetup-0.102.3290.0-x64.exe\"\n"
            + $"\"browser_download_url\": \"{address}\"";

        Assert.Equal(address, Regex.Match(release, query).Groups[1].Value);
    }

    [Theory]
    [InlineData("26.3", "FreeCAD2630")]
    [InlineData("1.1.4", "FreeCAD114")]
    public void TheFreeCadRuleNamesTheUninstallKeyOfItsInstaller(string version, string key)
    {
        var staged = ApplicationPackagerEngine.Services.StagingService.BuildDetection(DefinitionFixture.Load("freecad.json"), null, version);

        Assert.EndsWith(@"\Uninstall\" + key, staged.RegistryKeyRelative);
    }

    [Fact]
    public void BitwardenDownloadsTheRenamedCommercialInstaller()
    {
        Assert.EndsWith("/desktop-v{version}/bit-Bitwarden-Installer-{version}.exe", DefinitionFixture.Load("bitwarden.json").DownloadUrl);
    }

    [Theory]
    [InlineData("ownclouddesktop.json", "<a href=\"./7.2.0.20063/\">a</a><a href=\"./8.0.0.1/\">b</a>",
        "8.0.0.1/win/", "<a href=\"./notes.txt\">n</a>", "7.2.0.20063/win/",
        "<a href=\"./ownCloud-7.2.0.20063.x64.GPO.msi\">g</a><a href=\"./ownCloud-7.2.0.20063.x64.msi\">m</a>", "7.2.0.20063", "ownCloud-7.2.0.20063.x64.msi")]
    [InlineData("blender.json", "<a href=\"Blender5.3/\">5.3</a><a href=\"Blender5.4/\">5.4</a>",
        "Blender5.4/", "<a href=\"blender-5.4.0-linux-x64.tar.xz\">l</a>", "Blender5.3/",
        "<a href=\"blender-5.3.0-windows-x64.msi\">a</a><a href=\"blender-5.3.1-windows-x64.msi\">b</a>", "5.3.1", "blender-5.3.1-windows-x64.msi")]
    public async Task TheListingGoesToTheNewestFolderThatHoldsAWindowsInstaller(
        string file, string root, string emptyFolder, string emptyPage, string folder, string page, string version, string installer)
    {
        var scraper = DefinitionFixture.Load(file).VersionScraper;
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>
        {
            ["list/"] = Encoding.UTF8.GetBytes(root),
            ["list/" + emptyFolder] = Encoding.UTF8.GetBytes(emptyPage),
            ["list/" + folder] = Encoding.UTF8.GetBytes(page)
        });
        var config = new VersionScraperConfig { Type = scraper.Type, Url = server.Url("list/"), Pattern = scraper.Pattern, Hops = scraper.Hops };

        var (found, url) = await new ChainedHttpRegexScraper().GetVersionAndDownloadUrlAsync(config);

        Assert.Equal(version, found);
        Assert.Equal(server.Url("list/" + folder + installer), url);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(403)]
    [InlineData(0)]
    public async Task AFailedPageOfTheNewestFolderIsReportedAndNoOlderReleaseStandsIn(int status)
    {
        var scraper = DefinitionFixture.Load("blender.json").VersionScraper;
        var responses = new Dictionary<string, (string, byte[])>();
        if (status != 0) responses["list/Blender5.4/"] = ($"HTTP/1.1 {status} Failed", "<html>failed</html>"u8.ToArray());
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>
        {
            ["list/"] = "<a href=\"Blender5.3/\">5.3</a><a href=\"Blender5.4/\">5.4</a>"u8.ToArray(),
            ["list/Blender5.3/"] = "<a href=\"blender-5.3.0-windows-x64.msi\">a</a>"u8.ToArray()
        }, responses);
        var hops = scraper.Hops!.Select(h => new ScraperHop
        {
            Url = h.Url, Pattern = h.Pattern, SelectHighestVersion = h.SelectHighestVersion, FallBackToLowerMatch = h.FallBackToLowerMatch
        }).ToList();
        // Port 1 refuses the connection: curl itself fails.
        if (status == 0) hops[1].Url = "http://127.0.0.1:1/Blender{capture}/";
        var config = new VersionScraperConfig { Type = scraper.Type, Url = server.Url("list/"), Pattern = scraper.Pattern, Hops = hops };

        var ex = await Assert.ThrowsAsync<FetchFailedException>(() => new ChainedHttpRegexScraper().GetLatestVersionAsync(config));

        if (status != 0) Assert.Contains(status.ToString(), ex.Message);
    }

    [Fact]
    public async Task AFolderThatAnswers404FallsBackToTheLowerOne()
    {
        var scraper = DefinitionFixture.Load("blender.json").VersionScraper;
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>
        {
            ["list/"] = "<a href=\"Blender5.3/\">5.3</a><a href=\"Blender5.4/\">5.4</a>"u8.ToArray(),
            ["list/Blender5.3/"] = "<a href=\"blender-5.3.0-windows-x64.msi\">a</a>"u8.ToArray()
        });
        var config = new VersionScraperConfig { Type = scraper.Type, Url = server.Url("list/"), Pattern = scraper.Pattern, Hops = scraper.Hops };

        Assert.Equal("5.3.0", await new ChainedHttpRegexScraper().GetLatestVersionAsync(config));
    }

    [Fact]
    public async Task InkscapeTakesTheHighestWholeNumberedReleaseOfTheListingAndNotThePreRelease()
    {
        var scraper = DefinitionFixture.Load("inkscape.json").VersionScraper;
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>
        {
            ["list/"] = "<a href=\"/release/inkscape-1.0/\">1.0</a><a href=\"/release/inkscape-1.4.4/\">1.4.4</a><a href=\"/release/inkscape-1.4/\">1.4</a><a href=\"/release/inkscape-1.5alpha/\">1.5alpha</a>"u8.ToArray(),
            ["list/inkscape-1.4.4/"] = "<a href=\"/gallery/item/58917/inkscape-1.4.4.msi\">msi</a>"u8.ToArray()
        });
        var hops = scraper.Hops!.Select(h => new ScraperHop
        {
            Url = h.Url, Pattern = h.Pattern, SelectHighestVersion = h.SelectHighestVersion, FallBackToLowerMatch = h.FallBackToLowerMatch
        }).ToList();
        hops[1].Url = server.Url("list/inkscape-{version}/");
        var config = new VersionScraperConfig { Type = scraper.Type, Url = server.Url("list/"), Pattern = scraper.Pattern, Hops = hops };

        Assert.Equal("1.4.4", await new ChainedHttpRegexScraper().GetLatestVersionAsync(config));
    }

    [Theory]
    [InlineData("Bambu_Studio_v02.09.02.65-20261207204539.exe")]
    [InlineData("Bambu_Studio_win-v02.09.02.62-20261124164959.exe")]
    [InlineData("Bambu_Studio_win_v02.08.04.57-20260922164607.exe")]
    public void BambuStudioFindsTheWindowsInstallerUnderEveryNamePrefixTheVendorUsed(string asset)
    {
        var query = DefinitionFixture.Load("bambustudio.json").VersionScraper.DownloadUrlQuery!;
        var json = "\"browser_download_url\": \"https://github.com/bambulab/BambuStudio/releases/download/v1/Bambu_Studio_mac-v1-20261207204539.dmg\", " +
                   "\"browser_download_url\": \"https://github.com/bambulab/BambuStudio/releases/download/v1/" + asset + "\"";

        var match = System.Text.RegularExpressions.Regex.Match(json, query);

        Assert.True(match.Success);
        Assert.EndsWith("/" + asset, match.Groups[1].Value);
    }

    [Fact]
    public async Task OperaTakesTheHighestReleaseOfTheListing()
    {
        var scraper = DefinitionFixture.Load("opera.json").VersionScraper;
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>
        {
            ["list"] = "<a href=\"100.0.4815.20/\">a</a><a href=\"141.0.6089.55/\">b</a><a href=\"99.0.4788.77/\">c</a>"u8.ToArray()
        });

        var version = await new HttpRegexScraper().GetLatestVersionAsync(new VersionScraperConfig
        {
            Type = scraper.Type, Url = server.Url("list"), Pattern = scraper.Pattern, SelectHighestVersion = scraper.SelectHighestVersion
        });

        Assert.Equal("141.0.6089.55", version);
    }

    [Fact]
    public void KritaReadsTheStableListAndTakesAReleaseThatHasItsInstaller()
    {
        var scraper = DefinitionFixture.Load("krita.json").VersionScraper;

        Assert.Equal("https://download.kde.org/stable/krita/", scraper.Url);
        Assert.True(scraper.SelectHighestVersion);
        Assert.Equal("https://download.kde.org/stable/krita/{version}/krita-x64-{version}-setup.exe", scraper.ServedUrlTemplate);
    }

    [Theory]
    [InlineData("corretto-jdk8-x64.json")]
    [InlineData("corretto-jdk8-x86.json")]
    public void CorrettoJdk8RecordsAllFourPartsOfTheRelease(string file)
    {
        Assert.Null(DefinitionFixture.Load(file).VersionScraper.VersionTransform);
    }

    [Fact]
    public void CodeMeterReadsItsVersionFromTheInstaller()
    {
        var scraper = DefinitionFixture.Load("codemeterruntime.json").VersionScraper;

        Assert.Equal("FileVersion", scraper.Type);
        Assert.Equal("FileVersion", scraper.Pattern);
    }

    [Fact]
    public void TheOdbcDriverRefusesADownloadThatIsNotTheListedRelease()
    {
        var def = DefinitionFixture.Load("msodbcsql18.json");

        Assert.Contains("linkid=2378279", def.DownloadUrl);
        Assert.Equal("{version}", def.ExpectedPayloadVersion);
    }
}
