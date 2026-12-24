using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests.RealFlows;

/// <summary>
/// The test of the Intune package runs only where the real content prep tool is on the computer. The tool is found in
/// the file named by the variable APD_INTUNEWINAPPUTIL_PATH, or on PATH. A computer with no such file reports the
/// test as skipped, with the reason. A file that is there but is not the pinned build fails the test.
/// </summary>
public sealed class RequiresIntuneWinAppUtilFactAttribute : FactAttribute
{
    public const string PathVariable = "APD_INTUNEWINAPPUTIL_PATH";

    public static string? ToolPath()
    {
        var named = Environment.GetEnvironmentVariable(PathVariable);
        if (!string.IsNullOrWhiteSpace(named) && File.Exists(named)) return Path.GetFullPath(named);
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), "IntuneWinAppUtil.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    public RequiresIntuneWinAppUtilFactAttribute()
    {
        if (ToolPath() is null)
            Skip = $"IntuneWinAppUtil.exe is not on this computer. Put the pinned build {IntuneWinToolService.PinnedVersion} (SHA-256 {IntuneWinToolService.PinnedSha256}) in a file and set {PathVariable} to its path, or put it on PATH. The test does not download the tool.";
    }
}

/// <summary>
/// Flow F06 (Intune half): a staged MSI is packaged by the real IntuneWinAppUtil.exe and published to Intune.
/// Graph and the storage endpoint are simulated. Everything else is real: the tool run, the package file, the
/// payload upload and the requests that carry the size and the encryption values. The package is the source of
/// truth: the values in its Detection.xml and its payload must be what Graph receives.
/// </summary>
public sealed class IntunePackageRealToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "apd-intune-real-" + Guid.NewGuid().ToString("N"));

    public IntunePackageRealToolTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestCleanup.DeleteDirectory(_dir);

    private static StageManifest Manifest() => new()
    {
        AppName = "7-Zip",
        Publisher = "Igor Pavlov",
        SoftwareVersion = "24.08",
        Detection = new StageDetection
        {
            Type = "RegistryKeyValue",
            RegistryKeyRelative = @"SOFTWARE\7-Zip",
            ExpectedValue = "24.08",
            Operator = "GreaterEquals"
        }
    };

    [RequiresIntuneWinAppUtilFact]
    public async Task ThePublishSendsTheSizesTheEncryptionValuesAndThePayloadOfThePackageTheToolBuilt()
    {
        var tool = RequiresIntuneWinAppUtilFactAttribute.ToolPath()!;
        Assert.True(string.Equals(StagingService.ComputeSha256(tool), IntuneWinToolService.PinnedSha256, StringComparison.OrdinalIgnoreCase),
            $"The tool {tool} is not the pinned build {IntuneWinToolService.PinnedVersion}.");

        // The tool builds the package from a content folder that holds a real MSI.
        var content = Path.Combine(_dir, "content");
        Directory.CreateDirectory(content);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "WsusRules", "seven-zip.msi"), Path.Combine(content, "seven-zip.msi"));
        var built = await new IntuneWinToolService().BuildAsync(tool, content, "seven-zip.msi", Path.Combine(_dir, "out"), timeoutSec: 300);
        Assert.Equal(0, built.ToolExitCode);
        Assert.True(File.Exists(built.IntuneWinPath));

        // What the package holds, read without the product reader.
        XElement info;
        byte[] payload;
        using (var zip = ZipFile.OpenRead(built.IntuneWinPath))
        {
            using (var xml = zip.GetEntry(IntuneWinPackageReader.MetadataEntry)!.Open())
                info = XDocument.Load(xml).Root!;
            using var entry = zip.GetEntry(IntuneWinPackageReader.PayloadEntry)!.Open();
            using var copy = new MemoryStream();
            entry.CopyTo(copy);
            payload = copy.ToArray();
        }
        Assert.NotEmpty(payload);

        // Publish with Graph and the storage endpoint simulated. The storage PUT bodies are kept as bytes.
        var blocks = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var handler = new FakeGraphHandler((request, _) =>
        {
            var uri = request.RequestUri!.ToString();
            if (uri.Contains("/oauth2/v2.0/token"))
                return FakeGraphHandler.Json("""{"access_token":"fake-token","expires_in":3599}""");
            if (uri.Contains("blob.core.windows.net"))
            {
                if (uri.Contains("comp=block&", StringComparison.Ordinal) && request.Method == HttpMethod.Put)
                {
                    var id = Uri.UnescapeDataString(uri[(uri.IndexOf("blockid=", StringComparison.Ordinal) + "blockid=".Length)..]);
                    blocks[System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(id))] = request.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                }
                return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("") };
            }
            if (uri.Contains("mobileApps?$filter=") || uri.Contains("mobileApps?%24filter="))
                return FakeGraphHandler.Json("""{"value":[]}""");
            if (uri.EndsWith("/contentVersions") && request.Method == HttpMethod.Post)
                return FakeGraphHandler.Json("""{"id":"7"}""");
            if (uri.EndsWith("/files") && request.Method == HttpMethod.Post)
                return FakeGraphHandler.Json("""{"id":"file-1","uploadState":"azureStorageUriRequestPending"}""");
            if (uri.EndsWith("/commit") && request.Method == HttpMethod.Post)
                return FakeGraphHandler.Empty();
            if (uri.Contains("/files/file-1") && request.Method == HttpMethod.Get)
                return FakeGraphHandler.Json("""{"id":"file-1","uploadState":"commitFileSuccess","azureStorageUri":"https://x.blob.core.windows.net/c/b?sv=1"}""");
            if (request.Method == HttpMethod.Post || request.Method == HttpMethod.Patch)
                return FakeGraphHandler.Json("""{"id":"app-100"}""");
            return FakeGraphHandler.Json("{}");
        });
        using var service = new IntunePublishService(handler);
        var appId = await service.PublishAsync(built.IntuneWinPath, Manifest(), new IntunePublishOptions
        {
            TenantId = "tenant-id",
            ClientId = "client-id",
            ClientSecret = "secret",
            PollInterval = TimeSpan.Zero,
            CommitPollInterval = TimeSpan.Zero,
            PollTimeoutSec = 30,
            RetryBaseDelay = TimeSpan.Zero
        });
        Assert.Equal("app-100", appId);

        // The content file request carries the sizes of the package.
        var fileRequest = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post && r.Uri.EndsWith("/files"));
        var fileBody = JsonNode.Parse(fileRequest.Body)!.AsObject();
        Assert.Equal(long.Parse((string)info.Element("UnencryptedContentSize")!), (long)fileBody["size"]!);
        Assert.Equal(payload.LongLength, (long)fileBody["sizeEncrypted"]!);
        Assert.Equal((string)info.Element("FileName")!, (string?)fileBody["name"]);

        // The commit request carries the encryption values of the package.
        var commit = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post && r.Uri.EndsWith("/commit"));
        var encryption = JsonNode.Parse(commit.Body)!["fileEncryptionInfo"]!.AsObject();
        var source = info.Element("EncryptionInfo")!;
        foreach (var (json, element) in new[]
        {
            ("encryptionKey", "EncryptionKey"), ("macKey", "MacKey"), ("initializationVector", "InitializationVector"), ("mac", "Mac"),
            ("profileIdentifier", "ProfileIdentifier"), ("fileDigest", "FileDigest"), ("fileDigestAlgorithm", "FileDigestAlgorithm")
        })
        {
            Assert.False(string.IsNullOrEmpty((string?)source.Element(element)), $"The package has no {element}.");
            Assert.Equal((string?)source.Element(element), (string?)encryption[json]);
        }

        // The uploaded blocks, in order, are the payload of the package.
        Assert.NotEmpty(blocks);
        Assert.Equal(payload, blocks.Values.SelectMany(b => b).ToArray());
    }
}
