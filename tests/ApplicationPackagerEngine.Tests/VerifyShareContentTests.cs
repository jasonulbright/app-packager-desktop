using System.Text.Json.Nodes;
using System.Xml.Linq;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.Compliance;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The setting Verify the content on the file share with SHA-256 after the copy: off by default, off reads
/// nothing on the share, on reads each file once.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class VerifyShareContentTests : IDisposable
{
    private const string Label = "Verify the Content on the File Share with SHA-256 After the Copy";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-verify-share-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _saved = [];

    public VerifyShareContentTests()
    {
        foreach (var name in new[] { AppDataPaths.DataRootVariable, SettingsService.LauncherSiteCodeVariable, SettingsService.LauncherProviderVariable })
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, Path.Combine(_root, "data"));
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherProviderVariable, null);
        Directory.CreateDirectory(Local);
        Directory.CreateDirectory(Network);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string Local => Path.Combine(_root, "stage");
    private string Network => Path.Combine(_root, "share");

    private static byte[] Bytes(int length, byte seed)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++) bytes[i] = (byte)(seed + i % 251);
        return bytes;
    }

    private static void Put(string root, string relative, byte[] bytes)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>One large and two small files in the stage, copied to the share by the production sync.</summary>
    private StageManifest StageAndCopy()
    {
        Put(Local, "setup.exe", Bytes(1_200_000, 1));
        Put(Local, "install.ps1", Bytes(300, 2));
        Put(Local, Path.Combine("Files", "app.cfg"), Bytes(40, 3));
        var manifest = new StageManifest
        {
            AppName = "Contoso App",
            SoftwareVersion = "1.0",
            FileHashes = ManifestService.ComputeFileHashes(Local, ContentSyncService.ManifestFileName)
        };
        ContentSyncService.Sync(Local, Network, manifest);
        return manifest;
    }

    /// <summary>Changes one byte of a file on the share and restores its length and last write time.</summary>
    private void FlipOneByte(string relative)
    {
        var path = Path.Combine(Network, relative);
        var stamp = File.GetLastWriteTimeUtc(path);
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, stamp);
    }

    /// <summary>A reader that counts each open of a file on the share and can run a hook at the open.</summary>
    private sealed class CountingOpen
    {
        public List<string> Opened { get; } = [];
        public Action<string>? OnOpen { get; init; }

        public Stream Open(string path)
        {
            Opened.Add(path);
            OnOpen?.Invoke(path);
            return File.OpenRead(path);
        }
    }

    // ---- the setting

    [Fact]
    public void TheSettingIsOffByDefault()
    {
        Assert.False(new ContentDistributionSettings().VerifyShareContent);
        Assert.False(new AppSettings().ContentDistribution.VerifyShareContent);
        Assert.False(ContentDistributionResolver.For(new AppSettings(), "any").VerifyShareContent);
    }

    [Fact]
    public void TheSettingRoundTripsInTheSettingsFile()
    {
        var service = new SettingsService();
        var settings = service.Load();
        Assert.False(settings.ContentDistribution.VerifyShareContent);
        settings.ContentDistribution.VerifyShareContent = true;
        service.SaveOperatorEdit(settings);

        var stored = JsonNode.Parse(File.ReadAllText(SettingsService.SettingsPath))!["ContentDistribution"]!["VerifyShareContent"]!;
        Assert.True((bool)stored);
        var restored = new SettingsService().Load();
        Assert.True(restored.ContentDistribution.VerifyShareContent);
        Assert.True(ContentDistributionResolver.For(restored, "any").VerifyShareContent);

        restored.ContentDistribution.VerifyShareContent = false;
        service.SaveOperatorEdit(restored);
        Assert.False(new SettingsService().Load().ContentDistribution.VerifyShareContent);
    }

    [Fact]
    public void AStoredFileWithoutTheKeyLoadsAsOff()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsService.SettingsPath)!);
        File.WriteAllText(SettingsService.SettingsPath, """{"ContentDistribution":{"AutoDistribute":true}}""");

        Assert.False(new SettingsService().Load().ContentDistribution.VerifyShareContent);
    }

    // ---- the copy decides by length and last write time

    [Fact]
    public void TheCopyKeepsTheSourceTimestampSoASecondSyncLeavesEveryFileAlone()
    {
        var manifest = StageAndCopy();
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(Local, "setup.exe"));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(Path.Combine(Network, "setup.exe")));

        var again = ContentSyncService.Sync(Local, Network, manifest);

        Assert.Equal(3, again.Unchanged.Count);
        Assert.Empty(again.Copied);
        Assert.Empty(again.Refreshed);
    }

    [Fact]
    public void ADifferentLengthIsRefreshedAndADifferentTimeIsRefreshed()
    {
        var manifest = StageAndCopy();
        Put(Network, "install.ps1", Bytes(301, 2));
        File.SetLastWriteTimeUtc(Path.Combine(Network, "install.ps1"), File.GetLastWriteTimeUtc(Path.Combine(Local, "install.ps1")));
        File.SetLastWriteTimeUtc(Path.Combine(Network, "setup.exe"), File.GetLastWriteTimeUtc(Path.Combine(Local, "setup.exe")).AddMinutes(-5));

        var result = ContentSyncService.Sync(Local, Network, manifest);

        Assert.Equal(["install.ps1", "setup.exe"], result.Refreshed.OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(300, new FileInfo(Path.Combine(Network, "install.ps1")).Length);
    }

    [Fact]
    public void TimesWithinTwoSecondsCountAsEqual()
    {
        var manifest = StageAndCopy();
        File.SetLastWriteTimeUtc(Path.Combine(Network, "setup.exe"), File.GetLastWriteTimeUtc(Path.Combine(Local, "setup.exe")).AddSeconds(2));
        File.SetLastWriteTimeUtc(Path.Combine(Network, "install.ps1"), File.GetLastWriteTimeUtc(Path.Combine(Local, "install.ps1")).AddSeconds(-3));

        var result = ContentSyncService.Sync(Local, Network, manifest);

        Assert.Contains("setup.exe", result.Unchanged);
        Assert.Equal(["install.ps1"], result.Refreshed);
    }

    // ---- the check of the share

    [Fact]
    public void WithTheSettingOffNothingOnTheShareIsOpened()
    {
        var manifest = StageAndCopy();
        var open = new CountingOpen();

        var problems = ContentSyncService.VerifyShare(Network, manifest, hashContent: false, openRead: open.Open);

        Assert.Empty(problems);
        Assert.Empty(open.Opened);
    }

    [Fact]
    public void WithTheSettingOffAOneByteChangeOfEqualLengthAndTimeIsAccepted()
    {
        var manifest = StageAndCopy();
        FlipOneByte("setup.exe");

        Assert.Equal(3, ContentSyncService.Sync(Local, Network, manifest).Unchanged.Count);
        Assert.Empty(ContentSyncService.VerifyShare(Network, manifest, hashContent: false));
    }

    [Fact]
    public void WithTheSettingOnAOneByteChangeOfEqualLengthAndTimeIsReportedByPath()
    {
        var manifest = StageAndCopy();
        FlipOneByte("setup.exe");

        var problems = ContentSyncService.VerifyShare(Network, manifest, hashContent: true);

        Assert.Equal(["hash mismatch: setup.exe"], problems);
    }

    [Fact]
    public void WithTheSettingOnEachFileIsReadOnce()
    {
        var manifest = StageAndCopy();
        var open = new CountingOpen();

        var problems = ContentSyncService.VerifyShare(Network, manifest, hashContent: true, openRead: open.Open);

        Assert.Empty(problems);
        Assert.Equal(3, open.Opened.Count);
        Assert.Equal(3, open.Opened.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void TheLogHasALineForEachLargeFileAndOneSummaryForTheSmallOnes()
    {
        var manifest = StageAndCopy();
        var lines = new List<string>();

        ContentSyncService.VerifyShare(Network, manifest, hashContent: true, onProgress: lines.Add);

        Assert.Single(lines, l => l.Contains("setup.exe", StringComparison.Ordinal) && l.Contains("MiB", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("2 file(s) under 1 MiB", StringComparison.Ordinal));
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void AMismatchDoesNotStopTheOtherFilesFromBeingChecked()
    {
        var manifest = StageAndCopy();
        File.WriteAllBytes(Path.Combine(Network, "install.ps1"), Bytes(300, 9));
        File.WriteAllBytes(Path.Combine(Network, "Files", "app.cfg"), Bytes(40, 9));
        var open = new CountingOpen();

        var problems = ContentSyncService.VerifyShare(Network, manifest, hashContent: true, openRead: open.Open);

        Assert.Equal(3, open.Opened.Count);
        Assert.Contains("hash mismatch: install.ps1", problems);
        Assert.Contains("hash mismatch: Files\\app.cfg", problems);
        Assert.Equal(2, problems.Count);
    }

    [Fact]
    public void AnEntryWithoutAHashIsSkippedWithAWarning()
    {
        var manifest = StageAndCopy();
        manifest.FileHashes!.Single(h => h.RelativePath == "install.ps1").Sha256 = "";
        var open = new CountingOpen();
        var lines = new List<string>();

        var problems = ContentSyncService.VerifyShare(Network, manifest, hashContent: true, onProgress: lines.Add, openRead: open.Open);

        Assert.Empty(problems);
        Assert.Equal(2, open.Opened.Count);
        Assert.DoesNotContain(open.Opened, p => p.EndsWith("install.ps1", StringComparison.Ordinal));
        Assert.Single(lines, l => l.StartsWith("WARNING:", StringComparison.Ordinal) && l.Contains("1 file(s) have no SHA-256", StringComparison.Ordinal));
    }

    [Fact]
    public void AManifestWithoutHashEntriesGivesAWarningWhenTheSettingIsOn()
    {
        var lines = new List<string>();

        Assert.Empty(ContentSyncService.VerifyShare(Network, new StageManifest(), hashContent: true, onProgress: lines.Add));
        Assert.Single(lines, l => l.StartsWith("WARNING:", StringComparison.Ordinal) && l.Contains("no file hashes", StringComparison.Ordinal));

        lines.Clear();
        Assert.Empty(ContentSyncService.VerifyShare(Network, new StageManifest(), hashContent: false, onProgress: lines.Add));
        Assert.Empty(lines);
    }

    [Fact]
    public void AMissingFileAndAWrongLengthAreReportedWithoutReadingTheWrongFile()
    {
        var manifest = StageAndCopy();
        File.Delete(Path.Combine(Network, "Files", "app.cfg"));
        File.WriteAllBytes(Path.Combine(Network, "install.ps1"), Bytes(5, 1));
        var open = new CountingOpen();

        foreach (var hash in new[] { false, true })
        {
            var problems = ContentSyncService.VerifyShare(Network, manifest, hash, openRead: open.Open);
            Assert.Contains("missing: Files\\app.cfg", problems);
            Assert.Contains("length mismatch: install.ps1", problems);
        }
        Assert.DoesNotContain(open.Opened, p => p.EndsWith("install.ps1", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnlistedFileOnTheShareIsReportedByNameWithBothSettings()
    {
        var manifest = StageAndCopy();
        Put(Network, "leftover.txt", Bytes(3, 1));

        Assert.Contains("unexpected file: leftover.txt", ContentSyncService.VerifyShare(Network, manifest, false));
        Assert.Contains("unexpected file: leftover.txt", ContentSyncService.VerifyShare(Network, manifest, true));
    }

    [Fact]
    public void ACancelBetweenFilesStopsTheCheck()
    {
        var manifest = StageAndCopy();
        using var cts = new CancellationTokenSource();
        var open = new CountingOpen { OnOpen = _ => cts.Cancel() };

        Assert.Throws<OperationCanceledException>(
            () => ContentSyncService.VerifyShare(Network, manifest, true, ct: cts.Token, openRead: open.Open));

        Assert.Single(open.Opened);
    }

    [Fact]
    public void ACancelDuringTheReadOfALargeFileStopsTheRead()
    {
        Put(Local, "big.bin", Bytes(5 * 1024 * 1024, 4));
        var manifest = new StageManifest { FileHashes = ManifestService.ComputeFileHashes(Local, ContentSyncService.ManifestFileName) };
        ContentSyncService.Sync(Local, Network, manifest);
        using var cts = new CancellationTokenSource();
        var read = 0L;
        Stream Open(string path) => new TrackingStream(File.OpenRead(path), count =>
        {
            read = count;
            if (count >= 1024 * 1024) cts.Cancel();
        });

        Assert.Throws<OperationCanceledException>(
            () => ContentSyncService.VerifyShare(Network, manifest, true, ct: cts.Token, openRead: Open));

        Assert.InRange(read, 1, 3L * 1024 * 1024);
    }

    private sealed class TrackingStream(Stream inner, Action<long> onRead) : Stream
    {
        private long _total;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => _total; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            _total += n;
            onRead(_total);
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }

    // ---- the page and the guide

    private static string Repo(params string[] parts) => Path.Combine([CatalogServiceTests.RepositoryRoot(), .. parts]);

    private static XElement Box() => XDocument.Load(Repo("src", "ApplicationPackagerUI", "Views", "Pages", "SettingsPage.xaml")).Descendants()
        .Single(e => e.Name.LocalName == "CheckBox" && (string?)e.Attribute("Content") == Label);

    [Fact]
    public void TheSettingsPageHasTheCheckBoxWithItsBindingAndATooltip()
    {
        var box = Box();
        Assert.Equal("{Binding VerifyShareContent}", (string?)box.Attribute("IsChecked"));
        var tip = (string?)box.Attribute("ToolTip");
        Assert.Equal("chkVerifyShareContent", (string?)box.Attribute("AutomationProperties.AutomationId"));
        Assert.False(string.IsNullOrWhiteSpace(tip));
        Assert.True(tip!.Length <= 100, $"The tooltip has {tip.Length} characters.");
        Assert.EndsWith(".", tip);
    }

    [Fact]
    public void TheCheckBoxIsOnTheSamePageAsTheOtherDistributionOptions()
    {
        var name = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";
        var page = Box().Ancestors().First(e => ((string?)e.Attribute(name) ?? "").StartsWith("page_", StringComparison.Ordinal));

        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "CheckBox" && (string?)e.Attribute("Content") == "Distribute Content After Package");
    }

    [Fact]
    public void TheGuidePagesNameTheSetting()
    {
        Assert.Contains($"**{Label}**", File.ReadAllText(Repo("docs", "core", "settings-page.md")));
        var reference = File.ReadAllText(Repo("docs", "reference", "settings.md"));
        Assert.Contains(Label, reference);
        Assert.Contains("ContentDistribution.VerifyShareContent", reference);
        Assert.Contains(Label, File.ReadAllText(Repo("docs", "core", "publish-to-configmgr.md")));
    }

    [Fact]
    public void TheSettingIsInTheChangelogUnderAdded()
    {
        var text = File.ReadAllText(Repo("CHANGELOG.md")).Replace("\r\n", "\n");
        // The entry is the line that names the setting by the words of its label, up to the hash, in any letter case: the wording of the rest of the line can change.
        var name = Label[..(Label.IndexOf("SHA-256", StringComparison.Ordinal) + "SHA-256".Length)];
        Assert.StartsWith("Verify", name);
        var headings = new List<string>();
        var heading = "";
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith("### ", StringComparison.Ordinal)) heading = line[4..].Trim();
            else if (line.StartsWith("## ", StringComparison.Ordinal)) heading = "";
            else if (line.StartsWith("- ", StringComparison.Ordinal) && line.Contains(name, StringComparison.OrdinalIgnoreCase)) headings.Add(heading);
        }

        Assert.True(headings.Count > 0, "The changelog has no entry for the setting.");
        Assert.Contains("Added", headings);
    }

    [Fact]
    public void TheNewTextIsAsciiAndNeverSaysMecm()
    {
        var pieces = new List<string>
        {
            File.ReadAllText(Repo("src", "ApplicationPackagerEngine", "Services", "ContentSyncService.cs")),
            File.ReadAllText(Repo("tests", "ApplicationPackagerEngine.Tests", "VerifyShareContentTests.cs")),
            (string?)Box().Attribute("Content") ?? "",
            (string?)Box().Attribute("ToolTip") ?? ""
        };
        foreach (var file in new[] { Repo("docs", "core", "settings-page.md"), Repo("docs", "reference", "settings.md"), Repo("docs", "core", "publish-to-configmgr.md") })
            pieces.AddRange(File.ReadAllLines(file).Where(l => l.Contains("SHA-256", StringComparison.Ordinal)));

        foreach (var piece in pieces)
        {
            Assert.DoesNotContain(piece, c => c > 127);
            Assert.DoesNotContain("ME" + "CM", piece, StringComparison.Ordinal);
        }
    }
}
