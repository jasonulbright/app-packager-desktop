using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Content already on the share is not necessarily current. Re-staging the same
/// SoftwareVersion after editing a wrapper writes a file of the same name with a
/// different body, so a copy that skips existing destinations leaves the old
/// wrapper deployed. These tests drive the production synchronization against
/// temporary local directories.
/// </summary>
public sealed class ContentSyncTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "packr-sync-" + Guid.NewGuid().ToString("N"));

    private string Local => Path.Combine(_root, "stage");
    private string Network => Path.Combine(_root, "share");

    public ContentSyncTests()
    {
        Directory.CreateDirectory(Local);
        Directory.CreateDirectory(Network);
    }

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(_root)) return;
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private void WriteLocal(string relativePath, string content)
    {
        var path = Path.Combine(Local, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void WriteNetwork(string relativePath, string content)
    {
        var path = Path.Combine(Network, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>Gives the file on the share a last write time that differs from the staged source by more than the tolerance.</summary>
    private void AgeNetwork(string relativePath) =>
        File.SetLastWriteTimeUtc(Path.Combine(Network, relativePath), DateTime.UtcNow.AddMinutes(-10));

    private string ReadNetwork(string relativePath) =>
        File.ReadAllText(Path.Combine(Network, relativePath));

    /// <summary>A manifest whose hashes describe the local stage as it stands.</summary>
    private StageManifest ManifestForLocal() => new()
    {
        AppName = "Contoso App",
        SoftwareVersion = "1.0.0",
        FileHashes = ManifestService.ComputeFileHashes(Local, ContentSyncService.ManifestFileName)
    };

    [Fact]
    public void AChangedWrapperAtTheSameVersionIsRefreshed()
    {
        WriteLocal("install.ps1", "Start-Process -FilePath 'setup.exe' -ArgumentList '/S'");
        WriteNetwork("install.ps1", "Start-Process -FilePath 'setup.exe'");
        File.SetLastWriteTimeUtc(Path.Combine(Network, "install.ps1"), File.GetLastWriteTimeUtc(Path.Combine(Local, "install.ps1")));
        var manifest = ManifestForLocal();

        var result = ContentSyncService.Sync(Local, Network, manifest);

        Assert.Equal("Start-Process -FilePath 'setup.exe' -ArgumentList '/S'", ReadNetwork("install.ps1"));
        Assert.Equal(["install.ps1"], result.Refreshed);
        Assert.Empty(result.Copied);
        Assert.Empty(result.Unchanged);
    }

    /// <summary>A copy keeps the attributes of its source, and Windows refuses to overwrite a read-only or hidden file.</summary>
    [Theory]
    [InlineData(FileAttributes.ReadOnly)]
    [InlineData(FileAttributes.Hidden)]
    [InlineData(FileAttributes.ReadOnly | FileAttributes.Hidden)]
    public void AReadOnlyOrHiddenSourceCanBeRefreshedAgain(FileAttributes attributes)
    {
        var source = Path.Combine(Local, "setup.cfg");
        var copy = Path.Combine(Network, "setup.cfg");
        WriteLocal("setup.cfg", "first");
        File.SetAttributes(source, attributes);

        ContentSyncService.Sync(Local, Network, ManifestForLocal());

        Assert.False(File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly));
        File.SetAttributes(source, FileAttributes.Normal);
        File.WriteAllText(source, "second body");
        File.SetAttributes(source, attributes);

        var result = ContentSyncService.Sync(Local, Network, ManifestForLocal());

        Assert.Equal(["setup.cfg"], result.Refreshed);
        Assert.Equal("second body", ReadNetwork("setup.cfg"));
        Assert.False(File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void AReadOnlyFileThatAnEarlierCopyLeftOnTheShareIsRefreshed()
    {
        WriteLocal("setup.cfg", "new body");
        WriteNetwork("setup.cfg", "old");
        File.SetAttributes(Path.Combine(Network, "setup.cfg"), FileAttributes.ReadOnly);

        var result = ContentSyncService.Sync(Local, Network, ManifestForLocal());

        Assert.Equal(["setup.cfg"], result.Refreshed);
        Assert.Equal("new body", ReadNetwork("setup.cfg"));
    }

    [Fact]
    public void AnIdenticalFileIsLeftUntouched()
    {
        WriteLocal("payload.exe", "same bytes");
        WriteNetwork("payload.exe", "same bytes");
        File.SetLastWriteTimeUtc(Path.Combine(Network, "payload.exe"), File.GetLastWriteTimeUtc(Path.Combine(Local, "payload.exe")));
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(Network, "payload.exe"));
        var manifest = ManifestForLocal();

        var result = ContentSyncService.Sync(Local, Network, manifest);

        Assert.Equal(["payload.exe"], result.Unchanged);
        Assert.Empty(result.Refreshed);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(Path.Combine(Network, "payload.exe")));
    }

    [Fact]
    public void AMissingNestedFileIsCopiedWithItsDirectory()
    {
        WriteLocal(Path.Combine("Files", "config", "settings.xml"), "<config />");
        var manifest = ManifestForLocal();

        var result = ContentSyncService.Sync(Local, Network, manifest);

        Assert.Equal("<config />", ReadNetwork(Path.Combine("Files", "config", "settings.xml")));
        Assert.Equal([Path.Combine("Files", "config", "settings.xml")], result.Copied);
    }

    [Fact]
    public void TheRootStageManifestIsNeverCopied()
    {
        WriteLocal("install.ps1", "exit 0");
        WriteLocal(ContentSyncService.ManifestFileName, "{}");
        var manifest = ManifestForLocal();

        var result = ContentSyncService.Sync(Local, Network, manifest);

        Assert.False(File.Exists(Path.Combine(Network, ContentSyncService.ManifestFileName)));
        Assert.DoesNotContain(ContentSyncService.ManifestFileName, result.Copied);
        Assert.Equal(["install.ps1"], result.Copied);
    }

    /// <summary>
    /// A pre-v3 stage carries no FileHashes. The comparison does not need them: it looks at
    /// the length and the last write time, so re-staging still refreshes a changed wrapper.
    /// </summary>
    [Fact]
    public void ALegacyManifestWithNoHashesStillRefreshes()
    {
        WriteLocal("install.ps1", "new body");
        WriteNetwork("install.ps1", "old body");
        AgeNetwork("install.ps1");
        var legacy = new StageManifest { AppName = "Legacy", SoftwareVersion = "1.0.0", FileHashes = null };

        var result = ContentSyncService.Sync(Local, Network, legacy);

        Assert.True(result.UsedSourceHashes);
        Assert.Equal("new body", ReadNetwork("install.ps1"));
        Assert.Equal(["install.ps1"], result.Refreshed);
    }

    [Fact]
    public void ALegacyManifestLeavesAnIdenticalFileAlone()
    {
        WriteLocal("install.ps1", "same");
        WriteNetwork("install.ps1", "same");
        File.SetLastWriteTimeUtc(Path.Combine(Network, "install.ps1"), File.GetLastWriteTimeUtc(Path.Combine(Local, "install.ps1")));
        var legacy = new StageManifest { AppName = "Legacy", SoftwareVersion = "1.0.0" };

        var result = ContentSyncService.Sync(Local, Network, legacy);

        Assert.True(result.UsedSourceHashes);
        Assert.Equal(["install.ps1"], result.Unchanged);
    }

    /// <summary>A legacy stage has nothing to verify against, so verification passes.</summary>
    [Fact]
    public void ALegacyManifestVerifiesAsAPass()
    {
        WriteNetwork("install.ps1", "anything");

        Assert.Empty(ContentSyncService.Verify(Network, new StageManifest()));
    }

    [Fact]
    public void AChangedLocalPayloadIsRejectedAgainstTheManifest()
    {
        WriteLocal("payload.exe", "staged bytes");
        var manifest = ManifestForLocal();
        WriteLocal("payload.exe", "tampered bytes");

        var problems = ContentSyncService.Verify(Local, manifest);

        Assert.Contains(problems, p => p.Contains("hash mismatch") && p.Contains("payload.exe"));
    }

    [Fact]
    public void AMissingLocalPayloadIsRejectedAgainstTheManifest()
    {
        WriteLocal("payload.exe", "staged bytes");
        var manifest = ManifestForLocal();
        File.Delete(Path.Combine(Local, "payload.exe"));

        var problems = ContentSyncService.Verify(Local, manifest);

        Assert.Contains(problems, p => p.Contains("missing") && p.Contains("payload.exe"));
    }

    [Fact]
    public void AnUnexpectedDestinationFileIsReportedAndLeftInPlace()
    {
        WriteLocal("install.ps1", "exit 0");
        var manifest = ManifestForLocal();
        ContentSyncService.Sync(Local, Network, manifest);
        WriteNetwork("leftover.ps1", "from an older package");

        var problems = ContentSyncService.Verify(Network, manifest);

        Assert.Contains(problems, p => p.Contains("unexpected file") && p.Contains("leftover.ps1"));
        Assert.True(File.Exists(Path.Combine(Network, "leftover.ps1")));
    }

    [Fact]
    public void ASyncedTreeVerifiesAgainstItsManifest()
    {
        WriteLocal("install.ps1", "exit 0");
        WriteLocal(Path.Combine("Files", "payload.exe"), "bytes");
        var manifest = ManifestForLocal();

        ContentSyncService.Sync(Local, Network, manifest);

        Assert.Empty(ContentSyncService.Verify(Network, manifest));
    }

    [Fact]
    public void ACancelledSyncStopsRatherThanContinuing()
    {
        WriteLocal("a.txt", "one");
        WriteLocal("b.txt", "two");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => ContentSyncService.Sync(Local, Network, ManifestForLocal(), null, cts.Token));
    }

    [Fact]
    public void AMissingLocalStageIsReportedRatherThanCreatingAnEmptyShare()
    {
        var absent = Path.Combine(_root, "not-staged");

        Assert.Throws<DirectoryNotFoundException>(
            () => ContentSyncService.Sync(absent, Network, null));
    }
}
