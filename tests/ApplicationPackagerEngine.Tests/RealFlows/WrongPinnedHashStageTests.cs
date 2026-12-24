using System.IO.Compression;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests.RealFlows;

/// <summary>
/// Flow F03: a stage that downloads a payload whose SHA-256 differs from the pinned value must stop.
/// The door is StagingService.StageAsync over a local web server. The effect is a failed result with a
/// hash message and no stage-manifest.json anywhere under the download root.
/// </summary>
public sealed class WrongPinnedHashStageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "apd-wrong-hash-" + Guid.NewGuid().ToString("N"));

    public WrongPinnedHashStageTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestCleanup.DeleteDirectory(_dir);

    private static StagingService Service() =>
        new(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(),
            new WrapperGeneratorService(), new ManifestService());

    /// <summary>A ZIP shaped like the Anypoint Studio download: the launcher and the Studio feature folder.</summary>
    private string StudioZip()
    {
        var path = Path.Combine(_dir, "payload.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in new[]
        {
            "AnypointStudio/AnypointStudio.exe",
            "AnypointStudio/features/org.mule.tooling.studio_7.28.0.202608121221/feature.xml"
        })
        {
            using var stream = zip.CreateEntry(entry).Open();
            stream.Write("studio payload"u8);
        }
        return path;
    }

    private AppDefinition DefinitionFor(LoopbackFileServer server, string pinnedSha256)
    {
        var def = DefinitionFixture.Load("anypointstudio.json");
        def.VersionScraper = new VersionScraperConfig { Type = "HttpRegex", Url = server.Url("page"), Pattern = "(x)" };
        def.DownloadUrl = server.Url("AnypointStudio-{version}-win64.zip");
        def.PayloadSha256 = pinnedSha256;
        return def;
    }

    [Fact]
    public async Task APayloadThatDiffersFromThePinnedHashFailsTheStageAndLeavesNoManifest()
    {
        var zipPath = StudioZip();
        var realHash = StagingService.ComputeSha256(zipPath);
        // The pin is the real hash with the last digit changed, so it is a valid digest of another file.
        var wrongHash = realHash[..^1] + (realHash[^1] == '0' ? "1" : "0");
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>
        {
            ["AnypointStudio-7.28.0-win64.zip"] = File.ReadAllBytes(zipPath)
        });
        var root = Path.Combine(_dir, "root");

        var result = await Service().StageAsync(DefinitionFor(server, wrongHash), root, knownVersion: "7.28.0")
            .WaitAsync(TimeSpan.FromSeconds(120));

        Assert.False(result.Success);
        Assert.Contains("does not match the expected value", result.ErrorMessage);
        Assert.Contains(wrongHash, result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        var manifests = Directory.Exists(root)
            ? Directory.GetFiles(root, "stage-manifest.json", SearchOption.AllDirectories)
            : [];
        Assert.Empty(manifests);
    }

    [Fact]
    public async Task TheSamePayloadStagesWhenThePinnedHashIsRight()
    {
        var zipPath = StudioZip();
        using var server = new LoopbackFileServer(new Dictionary<string, byte[]>
        {
            ["AnypointStudio-7.28.0-win64.zip"] = File.ReadAllBytes(zipPath)
        });
        var root = Path.Combine(_dir, "root");

        var result = await Service().StageAsync(DefinitionFor(server, StagingService.ComputeSha256(zipPath)), root, knownVersion: "7.28.0")
            .WaitAsync(TimeSpan.FromSeconds(120));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Single(Directory.GetFiles(root, "stage-manifest.json", SearchOption.AllDirectories));
    }
}
