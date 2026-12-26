using System.Diagnostics;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// A local-source definition stages the highest file version in the chosen
/// folder, refuses an installer without a valid signature, and with Mode
/// Required never downloads.
/// </summary>
public sealed class LocalSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "packr-localsource-" + Guid.NewGuid().ToString("N"));

    public LocalSourceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static readonly LocalSourceConfig Widget = new() { Mode = "Required", Filter = "Widget*.exe" };

    [Fact]
    public void NoFolderIsRefused()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => LocalSourceResolver.Resolve("", Widget, "Widget"));
        Assert.Contains("No installer source folder is set for Widget", ex.Message);
        Assert.Contains(LocalSourceResolver.SettingsLocation, ex.Message);
    }

    [Fact]
    public void AMissingFolderIsRefused()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => LocalSourceResolver.Resolve(Path.Combine(_dir, "missing"), Widget, "Widget"));
        Assert.Contains("folder for Widget not found", ex.Message);
    }

    [Fact]
    public void AFolderWithoutAMatchingInstallerIsRefused()
    {
        var folder = Folder("empty");
        File.WriteAllText(Path.Combine(folder, "readme.txt"), "x");
        var ex = Assert.Throws<InvalidOperationException>(() => LocalSourceResolver.Resolve(folder, Widget, "Widget"));
        Assert.Contains("No installer matching 'Widget*.exe'", ex.Message);
    }

    [Fact]
    public void AFileVersionTieIsBrokenByWriteTime()
    {
        var folder = Folder("sources");
        var old = Path.Combine(folder, "Widget-1.0.exe");
        var current = Path.Combine(folder, "Widget-1.1.exe");
        File.WriteAllText(old, "x");
        File.WriteAllText(current, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        Assert.Equal(current, LocalSourceResolver.Resolve(folder, Widget, "Widget"));
    }

    [Theory]
    [InlineData("1.0.20261205001", "1.0.20261204001")]
    [InlineData("1.0.2147483648 (build)", "1.0.2147483647")]
    [InlineData("1.0.20261204001", "no version")]
    public void AFileVersionPartAboveInt32Ranks(string higher, string lower) =>
        Assert.True(LocalSourceResolver.RankText(higher).CompareTo(LocalSourceResolver.RankText(lower)) > 0);

    [Fact]
    public void TheHigherFileVersionWinsOverTheNewerWriteTime()
    {
        var sources = Directory.GetFiles(Environment.SystemDirectory, "*.exe")
            .Select(f => (Path: f, Version: LocalSourceResolver.RankVersion(f)))
            .Where(f => f.Version.CompareTo(VersionNumber.TryParse("0.0")) > 0)
            .GroupBy(f => f.Version).Select(g => g.First())
            .OrderBy(f => f.Version)
            .ToList();
        var (low, high) = (sources[0], sources[^1]);
        Assert.True(low.Version.CompareTo(high.Version) < 0);

        var folder = Folder("versions");
        var a = Path.Combine(folder, "Widget-a.exe");
        var b = Path.Combine(folder, "Widget-b.exe");
        File.Copy(high.Path, a);
        File.Copy(low.Path, b);
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-30));
        File.SetLastWriteTimeUtc(b, DateTime.UtcNow);

        Assert.Equal(a, LocalSourceResolver.Resolve(folder, Widget, "Widget"));
    }

    [Fact]
    public void AnExcludedFileIsSkipped()
    {
        var folder = Folder("exclude");
        File.WriteAllText(Path.Combine(folder, "Widget.exe"), "x");
        File.WriteAllText(Path.Combine(folder, "Widget_x64.exe"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(folder, "Widget.exe"), DateTime.UtcNow.AddDays(-2));

        var config = new LocalSourceConfig { Filter = "Widget*.exe", Exclude = ["*_x64*"] };
        Assert.Equal(Path.Combine(folder, "Widget.exe"), LocalSourceResolver.Resolve(folder, config, "Widget"));
    }

    [Fact]
    public void EveryMatchExcludedIsRefused()
    {
        var folder = Folder("allexcluded");
        File.WriteAllText(Path.Combine(folder, "Widget_x64.exe"), "x");

        var config = new LocalSourceConfig { Filter = "Widget*.exe", Exclude = ["*_x64*"] };
        var ex = Assert.Throws<InvalidOperationException>(() => LocalSourceResolver.Resolve(folder, config, "Widget"));
        Assert.Contains("No installer matching", ex.Message);
    }

    [Fact]
    public void ANonNumericFileVersionIsRefused()
    {
        var path = Path.Combine(Folder("plain"), "Widget.exe");
        File.WriteAllText(path, "x");
        var ex = Assert.Throws<InvalidOperationException>(() => LocalSourceResolver.ReadVersion(path));
        Assert.Contains("no numeric file version", ex.Message);
    }

    private static StagingService Service() =>
        new(new ScraperRegistry(), new DownloadService(), new MsiInspectionService(),
            new WrapperGeneratorService(), new ManifestService());

    private static AppDefinition Definition(string mode) => new()
    {
        Id = "localsourcetest",
        Vendor = "Contoso",
        Application = "Widget (x64)",
        Architecture = "x64",
        InstallerType = "EXE",
        InstallArgs = "/silent",
        VersionScraper = new VersionScraperConfig { Type = "HttpRegex", Url = "http://127.0.0.1:9/never", Pattern = "(x)" },
        DownloadUrl = "http://127.0.0.1:9/never.exe",
        InstallerFileName = "Widget-{version}.exe",
        LocalSource = new LocalSourceConfig { Mode = mode, Filter = "Widget*.exe" },
        Detection = new DetectionConfig
        {
            Type = "RegistryKeyValue",
            RegistryKeyTemplate = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Widget",
            PropertyType = "Version",
            Operator = "GreaterEquals"
        }
    };

    [Fact]
    public async Task ARequiredSourceWithoutAFolderRefusesTheStage()
    {
        var result = await Service().StageAsync(Definition("Required"), Folder("root"), knownVersion: "1.0.0");

        Assert.False(result.Success);
        Assert.Contains("No installer source folder is set for Widget (x64)", result.ErrorMessage);
    }

    [Fact]
    public async Task AnUnsignedLocalInstallerIsRefused()
    {
        var folder = Folder("unsigned");
        File.Copy(Path.Combine(Environment.SystemDirectory, "notepad.exe"), Path.Combine(folder, "Widget-1.exe"));

        var result = await Service().StageAsync(Definition("Required"), Folder("root"), knownVersion: "1.0.0",
            inputs: new StageInputs { LocalSourceFolder = folder });

        Assert.False(result.Success);
        Assert.Contains("Installer signature is", result.ErrorMessage);
        Assert.Contains("not Valid", result.ErrorMessage);
    }

    [Fact]
    public async Task ASignedLocalInstallerStagesUnderItsOwnFileVersionWithoutADownload()
    {
        var signed = typeof(object).Assembly.Location;
        Assert.Equal(0, AuthenticodeVerifier.Verify(signed));
        var fileVersion = FileVersionInfo.GetVersionInfo(signed).FileVersion!.Trim();
        var folder = Folder("signed");
        File.Copy(signed, Path.Combine(folder, "Widget-setup.exe"));
        var logs = new List<string>();

        var result = await Service().StageAsync(Definition("Optional"), Folder("root"), logs.Add, knownVersion: "999.0.0",
            inputs: new StageInputs { LocalSourceFolder = folder });

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(fileVersion, Path.GetFileName(result.ContentPath));
        Assert.True(File.Exists(Path.Combine(result.ContentPath, $"Widget-{fileVersion}.exe")));
        Assert.Contains(logs, l => l.Contains("is older than the published 999.0.0"));
        Assert.DoesNotContain(logs, l => l.StartsWith("Downloading", StringComparison.Ordinal));

        var manifest = new ManifestService().Read(result.ManifestPath);
        Assert.Equal(fileVersion, manifest.SoftwareVersion);
        Assert.Equal(fileVersion, manifest.Detection.ExpectedValue);
    }

    // ---- a definition that takes an unsigned file (RequireSignature false) ------------------------------

    private static string SignedFile => typeof(object).Assembly.Location;

    /// <summary>A second file with a valid embedded signature and other bytes than <see cref="SignedFile"/>.</summary>
    private static string OtherSignedFile => typeof(System.Linq.Enumerable).Assembly.Location;

    /// <summary>A copy of a file with an embedded signature in which one byte of the signed part has changed.</summary>
    private static void WriteTampered(string path)
    {
        var bytes = File.ReadAllBytes(SignedFile);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
    }

    private static AppDefinition UnsignedAllowed()
    {
        var def = Definition("Required");
        def.LocalSource!.RequireSignature = false;
        return def;
    }

    [Fact]
    public async Task ALocalInstallerThatChangedAfterSigningIsRefusedWhenAnUnsignedFileIsAllowed()
    {
        var folder = Folder("tampered");
        WriteTampered(Path.Combine(folder, "Widget-1.exe"));
        var root = Folder("root");

        var result = await Service().StageAsync(UnsignedAllowed(), root, knownVersion: "1.0.0",
            inputs: new StageInputs { LocalSourceFolder = folder });

        Assert.False(result.Success);
        Assert.Contains("Installer signature is HashMismatch, not Valid", result.ErrorMessage);
        Assert.Empty(Directory.GetFiles(root, "Widget-*.exe", SearchOption.AllDirectories));
    }

    [Fact]
    public void AnUnsignedLocalInstallerPassesWithAWarningWhenAnUnsignedFileIsAllowed()
    {
        var logs = new List<string>();

        StagingService.RequireLocalSignature(new LocalSourceConfig { RequireSignature = false },
            Path.Combine(Environment.SystemDirectory, "notepad.exe"), logs.Add);

        var line = Assert.Single(logs);
        Assert.StartsWith("WARNING: Installer signature is NotSigned, not Valid", line);
        Assert.EndsWith("staging it as found.", line);
    }

    [Fact]
    public void ASignedLocalInstallerPassesWithoutAWarningWhenAnUnsignedFileIsAllowed()
    {
        var logs = new List<string>();

        StagingService.RequireLocalSignature(new LocalSourceConfig { RequireSignature = false }, SignedFile, logs.Add);

        Assert.StartsWith("Installer signature          : Valid", Assert.Single(logs));
    }

    // ---- the digest of a local installer ----------------------------------------------------------------

    [Fact]
    public async Task TheManifestRecordsTheDigestOfTheCheckedLocalInstaller()
    {
        var fileVersion = FileVersionInfo.GetVersionInfo(SignedFile).FileVersion!.Trim();
        var folder = Folder("recorded");
        File.Copy(SignedFile, Path.Combine(folder, "Widget-setup.exe"));

        var result = await Service().StageAsync(Definition("Required"), Folder("root"), knownVersion: "1.0.0",
            inputs: new StageInputs { LocalSourceFolder = folder });

        Assert.True(result.Success, result.ErrorMessage);
        var recorded = Assert.Single(new ManifestService().Read(result.ManifestPath).VerifiedPayloads!);
        Assert.Equal($"Widget-{fileVersion}.exe", recorded.RelativePath);
        Assert.Equal(StagingService.ComputeSha256(SignedFile), recorded.Sha256);
    }

    /// <summary>Stages the signed file and puts another signed file over the staged copy at the first log line that <paramref name="at"/> accepts.</summary>
    private async Task<StagingResult> StageAndReplaceTheCopyAsync(Func<string, bool> at)
    {
        Assert.Equal(0, AuthenticodeVerifier.Verify(OtherSignedFile));
        Assert.NotEqual(StagingService.ComputeSha256(SignedFile), StagingService.ComputeSha256(OtherSignedFile));
        var folder = Folder("changed");
        File.Copy(SignedFile, Path.Combine(folder, "Widget-setup.exe"));
        var root = Folder("root");
        var replaced = false;

        var result = await Service().StageAsync(Definition("Required"), root, line =>
        {
            if (replaced || !at(line)) return;
            replaced = true;
            var staged = Assert.Single(Directory.GetFiles(root, "Widget-*.exe", SearchOption.AllDirectories));
            File.Copy(OtherSignedFile, staged, overwrite: true);
        }, knownVersion: "1.0.0", inputs: new StageInputs { LocalSourceFolder = folder });

        Assert.True(replaced, "The stage did not reach the log line of the replacement.");
        return result;
    }

    [Fact]
    public async Task AStagedCopyThatIsNotTheCheckedLocalInstallerIsRefused()
    {
        var result = await StageAndReplaceTheCopyAsync(line => line.StartsWith("Copied local installer", StringComparison.Ordinal));

        Assert.False(result.Success);
        Assert.Contains("changed during the stage", result.ErrorMessage);
    }

    [Fact]
    public async Task ALocalInstallerThatChangesAfterTheChecksStopsTheStageAtTheManifestWrite()
    {
        var fileVersion = FileVersionInfo.GetVersionInfo(SignedFile).FileVersion!.Trim();

        var result = await StageAndReplaceTheCopyAsync(line =>
            line.StartsWith("Installer signature", StringComparison.Ordinal) && line.Contains($"(Widget-{fileVersion}.exe)", StringComparison.Ordinal));

        Assert.False(result.Success);
        Assert.Contains("Stage integrity verification failed", result.ErrorMessage);
        Assert.False(File.Exists(result.ManifestPath));
    }
}
