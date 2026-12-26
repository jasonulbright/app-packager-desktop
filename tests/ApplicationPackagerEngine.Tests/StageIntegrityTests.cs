using System.IO.Compression;
using System.Text;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A downloaded program or payload is checked before the stage runs it or packages it: the signature of an EXE, MSI or MSP payload,
/// the ODT setup.exe, the layout bootstrapper and the installer inside a ZIP. A check that names a file also applies when the file
/// is already in the download root or in the content folder.
/// </summary>
public sealed class StageIntegrityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "apd-stage-integrity-" + Guid.NewGuid().ToString("N"));

    public StageIntegrityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string SignedFile => typeof(object).Assembly.Location;

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>A copy of a file with an embedded signature in which one byte of the signed part has changed.</summary>
    private string Tampered(string name)
    {
        var bytes = File.ReadAllBytes(SignedFile);
        bytes[bytes.Length / 2] ^= 0xFF;
        var path = Path.Combine(Folder("tampered"), name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>A real program with no embedded signature (it is signed through a catalog).</summary>
    private static string UnsignedProgram => Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private static StagingService Service() =>
        new(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(), new WrapperGeneratorService(), new ManifestService());

    private static AppDefinition Definition(string installerFileName = "Widget.exe") => new()
    {
        Id = "stageintegritytest",
        Vendor = "Contoso",
        Application = "Widget",
        Architecture = "x64",
        InstallerType = "EXE",
        InstallArgs = "/silent",
        VersionScraper = new VersionScraperConfig { Type = "HttpRegex", Url = "http://127.0.0.1:9/never", Pattern = "(x)" },
        DownloadUrl = "http://127.0.0.1:9/never/" + installerFileName,
        InstallerFileName = installerFileName,
        Detection = new DetectionConfig
        {
            Type = "RegistryKeyValue",
            RegistryKeyTemplate = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Widget",
            PropertyType = "Version",
            Operator = "GreaterEquals"
        }
    };

    /// <summary>The content folder of one version of the definition under the download root.</summary>
    private static string ContentFolder(string root, AppDefinition def, string version)
    {
        var folder = Path.Combine(StagingRootGuard.Prepare(root), StageFolder.Name(def), version);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // ---- the rule of the signature check ----------------------------------------------------------------

    [Fact]
    public void AFileThatChangedAfterSigningIsRefused()
    {
        var path = Tampered("Widget.exe");

        var ex = Assert.Throws<InvalidOperationException>(() => AuthenticodeVerifier.RefuseTamperedSignature(path));

        Assert.Contains("Installer signature is HashMismatch, not Valid", ex.Message);
    }

    [Fact]
    public void AnUnsignedFilePassesWithoutALogLine()
    {
        var logs = new List<string>();

        var status = AuthenticodeVerifier.RefuseTamperedSignature(UnsignedProgram, logs.Add);

        Assert.NotEqual(0, status);
        Assert.Empty(logs);
    }

    [Fact]
    public void AValidSignatureIsLogged()
    {
        var logs = new List<string>();

        var status = AuthenticodeVerifier.RefuseTamperedSignature(SignedFile, logs.Add);

        Assert.Equal(0, status);
        Assert.Contains(logs, l => l.StartsWith("Installer signature", StringComparison.Ordinal) && l.Contains("Valid"));
    }

    [Fact]
    public void ARevocationPassKeepsAValidResultWhenNoRevocationAnswerComes()
    {
        Assert.Equal(0, AuthenticodeVerifier.VerifyWithRevocation(SignedFile));
    }

    [Theory]
    [InlineData(unchecked((int)0x80096010), true)]
    [InlineData(unchecked((int)0x800B0111), true)]
    [InlineData(unchecked((int)0x800B010C), true)]
    [InlineData(unchecked((int)0x80092010), true)]
    [InlineData(unchecked((int)0x800B0100), false)]
    [InlineData(unchecked((int)0x800B0109), false)]
    [InlineData(unchecked((int)0x800B0101), false)]
    [InlineData(0, false)]
    public void OnlyAStatusThatShowsAChangedFileOrADistrustedSignerIsTampering(int status, bool tampering) =>
        Assert.Equal(tampering, AuthenticodeVerifier.ShowsTampering(status));

    [Theory]
    [InlineData(unchecked((int)0x800B010C))]
    [InlineData(unchecked((int)0x80092010))]
    public void ARevokedCertificateReadsAsNotTrusted(int status) =>
        Assert.Equal("NotTrusted", AuthenticodeVerifier.StatusText(status));

    // ---- the stage of a payload that is in the content folder --------------------------------------------

    [Fact]
    public async Task APayloadThatChangedAfterSigningIsNotStaged()
    {
        var def = Definition();
        var root = Folder("root");
        var tampered = Tampered("Widget.exe");
        File.Copy(tampered, Path.Combine(ContentFolder(root, def, "1.0.0"), "Widget.exe"));

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.False(result.Success);
        Assert.Contains("HashMismatch", result.ErrorMessage);
    }

    [Fact]
    public async Task AFileThatIsNotAnInstallerInTheContentFolderIsNotStaged()
    {
        var def = Definition();
        var root = Folder("root");
        File.WriteAllText(Path.Combine(ContentFolder(root, def, "1.0.0"), "Widget.exe"), "<html><body>The vendor page answered instead of the installer.</body></html>");

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.False(result.Success);
        Assert.Contains("is not a valid EXE", result.ErrorMessage);
    }

    [Fact]
    public async Task ASignedPayloadWithNoHashHasItsHashRecordedAfterTheCheck()
    {
        var def = Definition();
        var root = Folder("root");
        var content = ContentFolder(root, def, "1.0.0");
        File.Copy(SignedFile, Path.Combine(content, "Widget.exe"));

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.True(result.Success, result.ErrorMessage);
        var manifest = new ManifestService().Read(result.ManifestPath);
        var recorded = Assert.Single(manifest.VerifiedPayloads!);
        Assert.Equal("Widget.exe", recorded.RelativePath);
        Assert.Equal(StagingService.ComputeSha256(Path.Combine(result.ContentPath, "Widget.exe")), recorded.Sha256);
    }

    [Fact]
    public async Task AnUnsignedPayloadStagesAsBefore()
    {
        var def = Definition();
        var root = Folder("root");
        File.Copy(UnsignedProgram, Path.Combine(ContentFolder(root, def, "1.0.0"), "Widget.exe"));

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Null(new ManifestService().Read(result.ManifestPath).VerifiedPayloads);
    }

    // ---- the installer that Add From File saved ----------------------------------------------------------

    /// <summary>A definition with no download source whose payload is the saved installer.</summary>
    private static AppDefinition SavedDefinition(string installer)
    {
        var def = Definition();
        def.DownloadUrl = "";
        def.VersionScraper = new VersionScraperConfig { Type = "HttpRegex" };
        def.LocalInstaller = new LocalInstallerConfig { Path = installer, Sha256 = StagingService.ComputeSha256(installer), Version = "1.0.0" };
        return def;
    }

    [Fact]
    public async Task ASavedInstallerThatChangedAfterSigningIsNotStaged()
    {
        var def = SavedDefinition(Tampered("Widget.exe"));

        var result = await Service().StageAsync(def, Folder("root"));

        Assert.False(result.Success);
        Assert.Contains("HashMismatch", result.ErrorMessage);
    }

    [Fact]
    public async Task ARestageWithASavedInstallerThatIsRefusedLeavesThePreviousPayloadAndManifest()
    {
        var installer = Path.Combine(Folder("saved"), "Widget.exe");
        File.Copy(SignedFile, installer);
        var root = Folder("root");
        var first = await Service().StageAsync(SavedDefinition(installer), root);
        Assert.True(first.Success, first.ErrorMessage);
        var staged = Path.Combine(first.ContentPath, "Widget.exe");
        var before = StagingService.ComputeSha256(staged);
        var manifestBefore = File.ReadAllBytes(first.ManifestPath);

        File.Copy(Tampered("Widget.exe"), installer, overwrite: true);
        var second = await Service().StageAsync(SavedDefinition(installer), root);

        Assert.False(second.Success);
        Assert.Contains("HashMismatch", second.ErrorMessage);
        Assert.Equal(before, StagingService.ComputeSha256(staged));
        Assert.Equal(manifestBefore, File.ReadAllBytes(first.ManifestPath));
    }

    [Fact]
    public async Task ASavedInstallerWithAValidSignatureHasItsHashRecordedAfterTheCheck()
    {
        var installer = Path.Combine(Folder("saved"), "Widget.exe");
        File.Copy(SignedFile, installer);
        var def = SavedDefinition(installer);

        var result = await Service().StageAsync(def, Folder("root"));

        Assert.True(result.Success, result.ErrorMessage);
        var manifest = new ManifestService().Read(result.ManifestPath);
        var recorded = Assert.Single(manifest.VerifiedPayloads!);
        Assert.Equal("Widget.exe", recorded.RelativePath);
        Assert.Equal(StagingService.ComputeSha256(installer), recorded.Sha256, ignoreCase: true);
    }

    [Fact]
    public async Task AnUnsignedSavedInstallerStagesAsBefore()
    {
        var installer = Path.Combine(Folder("saved"), "Widget.exe");
        File.Copy(UnsignedProgram, installer);

        var result = await Service().StageAsync(SavedDefinition(installer), Folder("root"));

        Assert.True(result.Success, result.ErrorMessage);
    }

    // ---- ODT setup.exe and the layout bootstrapper ---------------------------------------------------------

    [Fact]
    public async Task ACachedOdtSetupWithoutAMicrosoftSignatureIsNotRunAndIsDeleted()
    {
        var def = new AppDefinition
        {
            Id = "odtintegritytest",
            Vendor = "Microsoft",
            Application = "Office Test",
            Architecture = "x64",
            InstallerType = "ODT",
            Odt = new OdtConfig { ProductIds = ["O365ProPlusRetail"] },
            VersionScraper = new VersionScraperConfig { Type = "CdnCab", Url = "http://127.0.0.1:9/v64.cab", Pattern = "I640Version" }
        };
        var root = Folder("root");
        var baseRoot = Path.Combine(StagingRootGuard.Prepare(root), StageFolder.Name(def));
        Directory.CreateDirectory(baseRoot);
        var setup = Path.Combine(baseRoot, "setup.exe");
        File.Copy(UnsignedProgram, setup);

        var result = await Service().StageAsync(def, root, knownVersion: "16.0.17000.20000");

        Assert.False(result.Success);
        Assert.Contains("signature status is", result.ErrorMessage);
        Assert.False(File.Exists(setup));
    }

    [Fact]
    public async Task ACachedBootstrapperWithoutAValidSignatureIsNotRunAndIsDeleted()
    {
        var layout = new BootstrapperLayoutConfig
        {
            BootstrapperUrl = "http://127.0.0.1:9/adksetup.exe",
            BootstrapperFileName = "adksetup.exe",
            // The folder of a lab run is deep. The path limit of the bundle is not what this test checks.
            MaxLayoutPathLength = 400,
            VersionSourceMsi = "Installers\\Component-x86*.msi",
            InstallPath = @"C:\Program Files (x86)\Windows Kits\10",
            Features = ["OptionId.DeploymentTools"]
        };
        var def = Definition();
        def.InstallerType = "EXE";
        def.BootstrapperLayout = layout;
        var root = Folder("root");
        var baseRoot = Path.Combine(StagingRootGuard.Prepare(root), StageFolder.Name(def));
        var cachedFolder = Path.Combine(baseRoot, "bootstrapper");
        Directory.CreateDirectory(cachedFolder);
        var bootstrapper = Path.Combine(cachedFolder, "adksetup.exe");
        File.Copy(UnsignedProgram, bootstrapper);

        var result = await Service().StageAsync(def, root, knownVersion: "10.1.1");

        Assert.False(result.Success);
        Assert.Contains("Installer signature is", result.ErrorMessage);
        Assert.False(File.Exists(bootstrapper));
    }

    // ---- the installer inside a ZIP ------------------------------------------------------------------------

    private static string Zip(string path, string entryName, string source)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        archive.CreateEntryFromFile(source, entryName);
        return path;
    }

    [Fact]
    public async Task AnInstallerInAZipThatChangedAfterSigningIsNotStaged()
    {
        var def = Definition("Widget.zip");
        var root = Folder("root");
        Zip(Path.Combine(ContentFolder(root, def, "1.0.0"), "Widget.zip"), "Setup.exe", Tampered("Setup.exe"));

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.False(result.Success);
        Assert.Contains("HashMismatch", result.ErrorMessage);
    }

    [Fact]
    public async Task AZipWithNoInstallerInsideIsRefusedWhenTheDefinitionNeedsAValidSignature()
    {
        var def = Definition("Widget.zip");
        def.RequireValidSignature = true;
        var root = Folder("root");
        var zip = Path.Combine(ContentFolder(root, def, "1.0.0"), "Widget.zip");
        File.Copy(ZipOf(("readme.txt", [1, 2, 3])), zip);

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.False(result.Success);
        Assert.Contains("holds no .msi or .exe file", result.ErrorMessage);
    }

    [Fact]
    public async Task AZipWithNoInstallerInsideStagesWhenTheDefinitionDoesNotNeedASignature()
    {
        var def = Definition("Widget.zip");
        var root = Folder("root");
        var zip = Path.Combine(ContentFolder(root, def, "1.0.0"), "Widget.zip");
        File.Copy(ZipOf(("readme.txt", [1, 2, 3])), zip);

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.DoesNotContain("holds no .msi or .exe file", result.ErrorMessage ?? "");
    }

    [Fact]
    public async Task TheInstallerOfAZipReplacesAFileOfTheSameNameInTheContentFolder()
    {
        var def = Definition("Widget.zip");
        var root = Folder("root");
        var content = ContentFolder(root, def, "1.0.0");
        Zip(Path.Combine(content, "Widget.zip"), "Setup.exe", SignedFile);
        File.WriteAllBytes(Path.Combine(content, "Setup.exe"), [(byte)'M', (byte)'Z', 1, 2, 3, 4, 5, 6, 7, 8]);

        var result = await Service().StageAsync(def, root, knownVersion: "1.0.0");

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(StagingService.ComputeSha256(SignedFile), StagingService.ComputeSha256(Path.Combine(result.ContentPath, "Setup.exe")));
    }

    private string ZipOf(params (string Name, byte[] Data)[] entries)
    {
        var path = Path.Combine(Folder("zips"), Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(data);
        }
        return path;
    }

    [Fact]
    public void AZipWithinTheLimitsIsExtracted()
    {
        var zip = ZipOf(("a/one.txt", [1, 2, 3]), ("two.txt", [4, 5]));
        var target = Path.Combine(_dir, "out");

        ZipPayload.ExtractBounded(zip, target);

        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(target, "a", "one.txt")));
        Assert.Equal([4, 5], File.ReadAllBytes(Path.Combine(target, "two.txt")));
    }

    [Fact]
    public void AZipWithMoreEntriesThanTheLimitIsRefused()
    {
        var zip = ZipOf(("1.txt", [1]), ("2.txt", [1]), ("3.txt", [1]));

        Assert.Throws<InstallerAnalysisException>(() => ZipPayload.ExtractBounded(zip, Path.Combine(_dir, "out"), maxEntries: 2));
    }

    [Fact]
    public void AZipThatExpandsPastTheLimitIsRefused()
    {
        var zip = ZipOf(("big.bin", new byte[4096]), ("more.bin", new byte[4096]));

        Assert.Throws<InstallerAnalysisException>(() => ZipPayload.ExtractBounded(zip, Path.Combine(_dir, "out"), maxBytes: 6000));
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("a/../../escape.txt")]
    [InlineData("stream.txt:hidden")]
    public void AnEntryThatLeavesTheExtractFolderIsRefused(string entry)
    {
        var zip = ZipOf((entry, [1]));
        var target = Path.Combine(_dir, "out");

        Assert.Throws<InvalidOperationException>(() => ZipPayload.ExtractBounded(zip, target));
        Assert.False(File.Exists(Path.Combine(_dir, "escape.txt")));
    }

    // ---- the stage lock in the download root ---------------------------------------------------------------

    [Fact]
    public async Task AStageIsHeldOffByALockFileInTheDownloadRootThatAnotherComputerHolds()
    {
        var root = Folder("root");
        var prepared = StagingRootGuard.Prepare(root);
        var folder = Path.Combine(prepared, "Contoso", "Tool", "1.0");
        var installer = Path.Combine(_dir, "Tool.exe");
        File.WriteAllBytes(installer, [(byte)'M', (byte)'Z', 1, 2]);
        var manifest = new StageManifest
        {
            AppName = "Tool", DisplayName = "Tool", Publisher = "Contoso", SoftwareVersion = "1.0",
            InstallerFile = "Tool.exe", InstallerType = "EXE", InstallArgs = "/S"
        };
        // The other computer opens the same file in the share with no sharing.
        using var other = new FileStream(StageLock.SharedLockPath(prepared, folder), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        var staging = Service();
        staging.StageLockTimeout = TimeSpan.FromMilliseconds(700);

        var result = await staging.StageDroppedInstallerAsync(manifest, installer, root);

        Assert.False(result.Success);
        Assert.Contains("Another stage of Tool 1.0", result.ErrorMessage);
        Assert.Contains("another computer", result.ErrorMessage);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task TheLockFileInTheDownloadRootIsFreeAgainAfterDisposeAndLeavesNoFile()
    {
        var prepared = StagingRootGuard.Prepare(Folder("root"));
        var folder = Path.Combine(prepared, "Contoso", "Tool", "1.0");

        (await StageLock.AcquireAsync(folder, "Tool 1.0", TimeSpan.FromSeconds(2), null, CancellationToken.None, sharedRoot: prepared)).Dispose();
        using var again = await StageLock.AcquireAsync(folder, "Tool 1.0", TimeSpan.FromSeconds(2), null, CancellationToken.None, sharedRoot: prepared);
        again.Dispose();

        Assert.False(File.Exists(StageLock.SharedLockPath(prepared, folder)));
        Assert.False(File.Exists(StageLock.LockPath(folder)));
    }

    [Fact]
    public void TheLockFileOfTheDownloadRootHasOneNameForEveryNameOfTheRoot()
    {
        var one = StageLock.SharedLockPath(@"\\server\share\root", @"\\server\share\root\Contoso\Tool\1.0");
        var other = StageLock.SharedLockPath(@"Z:\root", @"Z:\root\Contoso\Tool\1.0");

        Assert.Equal(Path.GetFileName(one), Path.GetFileName(other));
    }

    // ---- the cache of the FileVersion scraper -----------------------------------------------------------------

    [Fact]
    public void TwoUrlsWithOneFileNameHaveTwoCacheFiles()
    {
        var first = FileVersionScraper.ResolveFileName("https://one.example.test/download/setup.exe");
        var second = FileVersionScraper.ResolveFileName("https://two.example.test/download/setup.exe");

        Assert.NotEqual(first, second);
        Assert.EndsWith("-setup.exe", first, StringComparison.Ordinal);
        Assert.Equal(SharedDownloadCache.Key("https://one.example.test/download/setup.exe", "setup.exe"), first);
    }

    [Fact]
    public async Task TwoRefreshesOfOneCacheFileWriteTwoDifferentSideFiles()
    {
        var cache = Path.Combine(_dir, "cache-setup.exe");
        File.WriteAllBytes(cache, [1, 2, 3]);
        var sides = new List<string>();

        Task<bool> Runner(IReadOnlyList<string> args, string url, CancellationToken ct)
        {
            // The server answers 304: curl writes no file.
            sides.Add(args[args.ToList().IndexOf("-o") + 1]);
            return Task.FromResult(true);
        }

        await FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache, Runner, CancellationToken.None);
        await FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache, Runner, CancellationToken.None);

        Assert.Equal(2, sides.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(sides, side => Assert.EndsWith(".refresh", side, StringComparison.Ordinal));
        Assert.Equal([cache], Directory.GetFiles(_dir, "cache-setup.exe*"));
    }

    [Fact]
    public void ADownloadOfTheVersionScraperHasAFileSizeLimit()
    {
        var args = FileVersionScraper.BuildDownloadArguments(Path.Combine(_dir, "a.exe"), null).ToList();

        Assert.Equal(FileVersionScraper.MaxCacheBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), args[args.IndexOf("--max-filesize") + 1]);
    }

    // ---- limits on text and files from a vendor ------------------------------------------------------------------

    private const string HeavyPattern = "^(a+)+$";
    private static readonly string HeavyText = new string('a', 30) + "!";

    [Fact]
    public void APatternThatBacktracksWithoutEndStopsAsAFetchFailure()
    {
        var ex = Assert.Throws<FetchFailedException>(() => HttpRegexScraper.ExtractVersion(HeavyText, HeavyPattern, selectHighest: false));

        Assert.Contains("ran for more than 5 seconds", ex.Message);
    }

    [Fact]
    public void ThePatternOfAFeedHashStopsAsAFetchFailure()
    {
        var config = new VersionScraperConfig { Type = "HttpRegex", PayloadHashQuery = HeavyPattern };

        Assert.Throws<FetchFailedException>(() => StagingService.ExtractFeedHash(HeavyText, config, "1.0"));
    }

    [Fact]
    public void ThePatternOfAFeedBuildStopsAsAFetchFailure()
    {
        var config = new VersionScraperConfig { Type = "HttpRegex", BuildQuery = HeavyPattern };

        Assert.Throws<FetchFailedException>(() => StagingService.ExtractFeedBuild(HeavyText, config, "1.0"));
    }

    [Fact]
    public void ThePatternOfAnExtraFileStopsAsAFetchFailure()
    {
        var file = new ExtraFileConfig { FileName = "x.msix", DownloadUrlQuery = HeavyPattern };

        Assert.Throws<FetchFailedException>(() => ExtraFileService.ResolveUrl(file, HeavyText, "1.0"));
    }

    [Fact]
    public void ThePatternOfAZipEntryTokenStopsAsAFailure()
    {
        var zip = ZipOf((HeavyText, [1]));
        var config = new ZipPayloadConfig
        {
            InstallDir = @"C:\Program Files\Widget",
            // A flat ZIP keeps the entry name as it is, so the anchored pattern reads the whole name.
            FlatExtract = true,
            EntryTokens = new Dictionary<string, string> { ["token"] = HeavyPattern }
        };

        Assert.Throws<FetchFailedException>(() => ZipPayload.Inspect(zip, config));
    }

    [Fact]
    public void AZipEntryPastTheLimitIsNotCopied()
    {
        var zip = ZipOf(("big.bin", new byte[4096]));
        using var archive = ZipFile.OpenRead(zip);

        Assert.Throws<InvalidDataException>(() => VendorLimits.CopyEntry(archive.Entries[0], Path.Combine(_dir, "copy.bin"), 1000));
        Assert.Throws<InvalidDataException>(() => VendorLimits.ReadEntryText(archive.Entries[0], 1000));
    }

    [Fact]
    public async Task ACancelOfTheDellCatalogCheckReachesTheCaller()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var config = new VersionScraperConfig { Type = "DellCatalog", Url = "https://127.0.0.1:9/CatalogPC.cab" };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DellCatalogScraper().GetLatestVersionAsync(config, cancelled.Token));
    }

    // ---- a child process that writes a lot --------------------------------------------------------------------------

    [Fact]
    public async Task AChildThatWritesMoreThanAPipeHoldsEndsWithItsExitCode()
    {
        var exitCode = await StagingService.RunInstallerProcessAsync(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/c for /L %i in (1,1,60000) do @echo 0123456789012345678901234567890123456789012345678901234567890123",
            TimeSpan.FromSeconds(60), CancellationToken.None);

        Assert.Equal(0, exitCode);
    }

    // ---- the shared download cache -----------------------------------------------------------------------------------

    [Fact]
    public async Task TheEntryOfARefetchIsMadeFromTheFileThatPassedTheCheck()
    {
        var body = Encoding.ASCII.GetBytes("MZ payload that the check accepts");
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var url = $"http://127.0.0.1:{((System.Net.IPEndPoint)listener.LocalEndpoint).Port}/setup.exe";
        var serving = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var buffer = new byte[4096];
            _ = await stream.ReadAsync(buffer);
            var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head);
            await stream.WriteAsync(body);
        });
        var cacheRoot = Path.Combine(_dir, "_cache");
        var target = Path.Combine(_dir, "a", "setup.exe");
        var cached = Path.Combine(cacheRoot, SharedDownloadCache.Key(url, "setup.exe"));

        try
        {
            await SharedDownloadCache.RefetchAsync(new DownloadService(), url, target, cacheRoot, path =>
            {
                // Another stage changes a side file in the shared folder while the check runs.
                foreach (var side in Directory.GetFiles(cacheRoot, "*.refetch")) File.WriteAllText(side, "changed by another stage");
            });
        }
        finally
        {
            listener.Stop();
            try { await serving; } catch (Exception) { }
        }

        Assert.Equal(File.ReadAllBytes(target), File.ReadAllBytes(cached));
        Assert.NotEqual("changed by another stage", File.ReadAllText(cached));
    }
}