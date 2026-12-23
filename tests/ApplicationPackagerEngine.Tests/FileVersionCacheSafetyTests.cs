using System.Security.Cryptography;
using System.Text;
using ApplicationPackagerEngine.Scrapers;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The version cache of the FileVersion scraper holds a whole file or no file. A download that ends early
/// leaves nothing at the cache path, and the fallback name of a cache file is the same in every process.
/// </summary>
public sealed class FileVersionCacheSafetyTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "apd-fvcache-" + Guid.NewGuid().ToString("N"));

    public FileVersionCacheSafetyTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    // The runner stands for curl: it writes the file named after -o.
    private static string OutFile(IReadOnlyList<string> args) => args[args.ToList().IndexOf("-o") + 1];

    [Fact]
    public async Task AFirstDownloadThatEndsWithAnErrorAfterWritingBytes_LeavesNoFileAtTheCachePath()
    {
        var cache = Path.Combine(_folder, "setup.exe");

        await Assert.ThrowsAsync<OperationCanceledException>(() => FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache,
            (args, _, _) =>
            {
                File.WriteAllBytes(OutFile(args), [1, 2, 3]);
                throw new OperationCanceledException();
            }, CancellationToken.None));

        Assert.False(File.Exists(cache));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task AFirstDownloadThatFails_LeavesNoFile()
    {
        var cache = Path.Combine(_folder, "setup.exe");

        await FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache,
            (args, _, _) => { File.WriteAllBytes(OutFile(args), [1, 2, 3]); return Task.FromResult(false); }, CancellationToken.None);

        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task AFirstDownloadThatSucceeds_LeavesTheWholeFileAtTheCachePathOnly()
    {
        var cache = Path.Combine(_folder, "setup.exe");

        await FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache,
            (args, _, _) => { File.WriteAllBytes(OutFile(args), [1, 2, 3]); return Task.FromResult(true); }, CancellationToken.None);

        Assert.Equal([cache], Directory.GetFiles(_folder));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(cache));
    }

    [Fact]
    public void TheFallbackNameOfACacheFileComesFromTheUrlAndIsTheSameInEveryProcess()
    {
        const string url = "https://example.test/download?id=7";
        var expected = "download-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32].ToLowerInvariant() + ".tmp";

        Assert.Equal(expected, FileVersionScraper.ResolveFileName(url));
    }

    [Fact]
    public void TheFilesThatEarlierVersionsNamedByTheLastSegmentOfTheAddressAreDeleted_AndTheFilesOfThisVersionStay()
    {
        const string url = "https://example.test/setup.exe";
        var current = Path.Combine(_folder, FileVersionScraper.ResolveFileName(url));
        var currentSide = current + "." + Guid.NewGuid().ToString("N") + ".part";
        var fallback = Path.Combine(_folder, FileVersionScraper.ResolveFileName("https://example.test/download?id=7"));
        var legacy = new[] { "setup.exe", "setup.exe.refresh", "setup.exe." + Guid.NewGuid().ToString("N") + ".part", "Teams_windows_x64.msi" };
        var unrelated = Path.Combine(_folder, "notes.txt");
        foreach (var path in legacy.Select(name => Path.Combine(_folder, name)).Concat(new[] { current, currentSide, fallback, unrelated }))
            File.WriteAllBytes(path, [1, 2, 3]);

        var deleted = FileVersionScraper.DeleteLegacyEntries(_folder);

        Assert.Equal(legacy.Length, deleted);
        Assert.Equal(new[] { current, currentSide, fallback, unrelated }.Order(StringComparer.OrdinalIgnoreCase), Directory.GetFiles(_folder).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ACacheFolderThatIsAJunctionIsNotSwept()
    {
        var target = Path.Combine(_folder, "target");
        Directory.CreateDirectory(target);
        var file = Path.Combine(target, "setup.exe");
        File.WriteAllBytes(file, [1, 2, 3]);
        var link = Path.Combine(_folder, "link");
        var made = await ApplicationPackagerEngine.Services.BoundedProcessRunner.RunAsync(
            new System.Diagnostics.ProcessStartInfo(ApplicationPackagerEngine.Services.SystemPrograms.Cmd) { ArgumentList = { "/c", "mklink", "/J", link, target } },
            TimeSpan.FromSeconds(30));
        Assert.Equal(0, made.ExitCode);

        var deleted = FileVersionScraper.DeleteLegacyEntries(link);

        Assert.Equal(0, deleted);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task TwoFirstDownloadsOfOneUrlWriteTwoDifferentSideFiles()
    {
        var cache = Path.Combine(_folder, "setup.exe");
        var sides = new List<string>();
        var gate = new TaskCompletionSource();

        async Task<bool> Runner(IReadOnlyList<string> args, string url, CancellationToken ct)
        {
            lock (sides) sides.Add(OutFile(args));
            await gate.Task;
            File.WriteAllBytes(OutFile(args), [1, 2, 3]);
            return true;
        }

        var first = FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache, Runner, CancellationToken.None);
        var second = FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache, Runner, CancellationToken.None);
        Assert.True(SpinWait.SpinUntil(() => { lock (sides) return sides.Count == 2; }, TimeSpan.FromSeconds(10)));
        gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(2, sides.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal([cache], Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task ASideFileAHardKillLeftBehindIsDeletedAfterADay()
    {
        var cache = Path.Combine(_folder, "setup.exe");
        var stale = cache + ".0123456789abcdef.part";
        var fresh = cache + ".fedcba9876543210.part";
        File.WriteAllBytes(stale, [1]);
        File.WriteAllBytes(fresh, [1]);
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2));

        await FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache,
            (args, _, _) => Task.FromResult(false), CancellationToken.None);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public async Task AWholeFileThatAnotherRunHoldsAtTheCachePath_IsEnoughAndIsNotAnError()
    {
        var cache = Path.Combine(_folder, "setup.exe");
        FileStream? holder = null;
        try
        {
            // The other run has moved its whole file into place and still holds it when this run moves its own.
            await FileVersionScraper.DownloadAsync("https://example.test/setup.exe", cache, (args, _, _) =>
            {
                File.WriteAllBytes(OutFile(args), [1, 2, 3]);
                holder = new FileStream(cache, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                holder.Write([9, 9, 9, 9]);
                holder.Flush();
                return Task.FromResult(true);
            }, CancellationToken.None);
        }
        finally { holder?.Dispose(); }

        Assert.Equal([9, 9, 9, 9], File.ReadAllBytes(cache));
        Assert.Equal([cache], Directory.GetFiles(_folder));
    }
}
