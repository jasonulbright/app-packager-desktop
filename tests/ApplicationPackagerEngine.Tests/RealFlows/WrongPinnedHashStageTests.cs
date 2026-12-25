using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests.RealFlows;

/// <summary>
/// Stages a ZIP payload from a local web server. A pinned SHA-256 that is not the payload's must stop the stage
/// with a hash message and leave no stage-manifest.json under the download root.
/// </summary>
public sealed class WrongPinnedHashStageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "apd-wrong-hash-" + Guid.NewGuid().ToString("N"));

    public WrongPinnedHashStageTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestCleanup.DeleteDirectory(_dir);

    private static StagingService Service() =>
        new(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(),
            new WrapperGeneratorService(), new ManifestService());

    /// <summary>A ZIP whose top folder carries the name of the definition's InstallDir and holds its required entry.</summary>
    private string StudioZip()
    {
        var path = Path.Combine(_dir, "payload.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var stream = zip.CreateEntry("AnypointStudio/AnypointStudio.exe").Open();
        stream.Write("studio payload"u8);
        return path;
    }

    /// <summary>A definition of its own, so a change to a shipped definition cannot break this test. The version is given to StageAsync, so no scraper runs.</summary>
    private static AppDefinition DefinitionFor(LoopbackFileServer server, string pinnedSha256)
    {
        var json = new JsonObject
        {
            ["Schema"] = 1,
            ["Id"] = "pinnedhashstudio",
            ["Vendor"] = "Contoso Ltd",
            ["Application"] = "Contoso Studio",
            ["StageFolderName"] = "Contoso Studio (x64)",
            ["Architecture"] = "x64",
            ["InstallerType"] = "EXE",
            ["InstallerFramework"] = "ZIP",
            ["DownloadUrl"] = server.Url("AnypointStudio-{version}-win64.zip"),
            ["RequirePayloadHash"] = true,
            ["PayloadSha256"] = pinnedSha256,
            ["ZipPayload"] = new JsonObject
            {
                ["InstallDir"] = @"C:\AnypointStudio",
                ["RequiredEntries"] = new JsonArray("AnypointStudio/AnypointStudio.exe")
            },
            ["Detection"] = new JsonObject
            {
                ["Type"] = "File",
                ["FilePath"] = @"C:\AnypointStudio",
                ["FileName"] = "AnypointStudio.exe",
                ["PropertyType"] = "Existence",
                ["Is64Bit"] = true
            }
        }.ToJsonString();
        return JsonSerializer.Deserialize<AppDefinition>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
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
