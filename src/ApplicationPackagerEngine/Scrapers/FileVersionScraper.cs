using System.Diagnostics;
using System.IO.Compression;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Scrapers;

/// <summary>
/// Extracts version by downloading the installer and reading file properties.
/// Used for apps with no version API — the installer itself is the only version source.
///
/// Pattern field specifies the version source:
///   "FileVersion"       — FileVersionInfo.FileVersion (EXE)
///   "ProductVersion"    — FileVersionInfo.ProductVersion (EXE/bootstrapper)
///   "MsiProductVersion" — MSI ProductVersion property via COM
///   "ZipMsiProductVersion" — the same property of the one MSI inside a ZIP
///
/// Downloaded files are cached in the per-user data folder, under
/// AppDataPaths.Root\FileVersionCache (APP_PACKAGER_DATA_ROOT moves it), so that
/// Stage can reuse the already-downloaded installer instead of re-downloading.
///
/// Retention: a file stays until a newer release replaces it or the user
/// deletes the folder. The folder is also bounded: before each download the
/// oldest files are deleted while the folder holds more than MaxCacheBytes.
/// The first use in a process deletes the folder that earlier versions kept
/// in %TEMP%; nothing from it is migrated. It also deletes the files that earlier
/// versions named by the last segment of the address: no later version reads them.
///
/// With Hops set, the hops run first (ChainedHttpRegexScraper semantics) and
/// their "url" capture names the file to download, for a vendor whose page
/// links the current build but publishes no version string. Staging reads the
/// same URL through ResolveDownloadUrlAsync; DownloadUrlQuery must be
/// non-empty ("CHAINED") for staging to ask.
///
/// With ProbeFloor set, Url carries a {build} placeholder and the HeadProbe build
/// walk names the file instead, for a vendor whose only published fact is which
/// numbered setup the download host still serves.
/// </summary>
public sealed class FileVersionScraper : IVersionScraper
{
    public string Type => "FileVersion";

    /// <summary>The size limit of the cache folder: 2 GiB. It is also the limit of one downloaded file and of one file read from a ZIP.</summary>
    public const long MaxCacheBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>The largest AppxManifest.xml that the scraper reads: 1 MiB.</summary>
    private const int MaxManifestBytes = 1024 * 1024;

    private const string LegacyTempFolderName = "SRLPackr-FileVersionCache";
    private static int _legacyTempChecked;

    /// <summary>The cache folder, below the per-user data root. It follows APP_PACKAGER_DATA_ROOT.</summary>
    public static string CacheDir => Path.Combine(Services.AppDataPaths.Root, "FileVersionCache");

    /// <summary>
    /// Creates the cache folder and proves that it can be read.
    /// Fails with a message that names the folder when it cannot be used.
    /// </summary>
    public static string EnsureCacheDir()
    {
        var dir = CacheDir;
        try
        {
            Directory.CreateDirectory(dir);
            _ = Directory.EnumerateFileSystemEntries(dir).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                $"The FileVersion cache folder cannot be used: {dir}. Check that the folder exists and that this Windows user can read and write it. {ex.Message}", ex);
        }
        DeleteLegacyTempCache();
        DeleteLegacyEntries(dir);
        return dir;
    }

    private static readonly System.Text.RegularExpressions.Regex CurrentEntryName =
        new(@"^(?:[0-9a-f]{16}-|download-[0-9a-f]{32}\.tmp)", System.Text.RegularExpressions.RegexOptions.Compiled);

    // What earlier versions wrote: the file of a download named by the last segment of its address, and the side files of a download and a refresh.
    private static readonly System.Text.RegularExpressions.Regex LegacyEntryName =
        new(@"\.(?:exe|msi|msp|msix|msixbundle|appx|appxbundle|zip|cab|7z|tmp|part|refresh)$",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly object LegacyEntriesGate = new();
    private static string? _legacyEntriesCheckedFor;

    /// <summary>
    /// Deletes the files that earlier versions kept under the last segment of the address, such as setup.exe. A file of this version starts with
    /// the hash of its address (<see cref="ResolveFileName"/>), so an old file is never read again and only takes room. A folder is checked once
    /// while the process stays on it. Errors are ignored.
    /// </summary>
    public static int DeleteLegacyEntries(string dir)
    {
        lock (LegacyEntriesGate)
        {
            if (string.Equals(_legacyEntriesCheckedFor, dir, StringComparison.OrdinalIgnoreCase)) return 0;
            _legacyEntriesCheckedFor = dir;
        }
        var deleted = 0;
        try
        {
            // A junction here would point the sweep at a folder that is not the cache.
            if (Services.AppDataPaths.IsReparsePointDirectory(dir))
            {
                System.Diagnostics.Trace.WriteLine($"The FileVersion cache folder is a junction or symbolic link, so the earlier cache files are not deleted: {dir}");
                return 0;
            }
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles()
                         .Where(f => LegacyEntryName.IsMatch(f.Name) && !CurrentEntryName.IsMatch(f.Name) && (f.Attributes & FileAttributes.ReparsePoint) == 0).ToList())
            {
                try { file.Delete(); deleted++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Trace.WriteLine($"An earlier cache file was not deleted ({ex.GetType().Name}): {file.FullName}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"The earlier cache files could not be listed ({ex.GetType().Name}): {dir}");
        }
        return deleted;
    }

    /// <summary>Deletes the %TEMP% folder of earlier versions, once for each process. Errors are ignored.</summary>
    private static void DeleteLegacyTempCache()
    {
        if (Interlocked.Exchange(ref _legacyTempChecked, 1) == 1) return;
        try
        {
            var legacy = Path.Combine(Path.GetTempPath(), LegacyTempFolderName);
            if (Directory.Exists(legacy) && !Services.AppDataPaths.IsReparsePointDirectory(legacy))
                Directory.Delete(legacy, recursive: true);
        }
        catch { }
    }

    /// <summary>
    /// Deletes the oldest files (by last write time) until the folder holds at
    /// most <paramref name="maxBytes"/>. The file at <paramref name="keepPath"/> is not deleted.
    /// </summary>
    public static int TrimCache(string dir, long maxBytes, string? keepPath = null)
    {
        var files = new DirectoryInfo(dir).EnumerateFiles().OrderBy(f => f.LastWriteTimeUtc).ToList();
        var total = files.Sum(f => f.Length);
        var deleted = 0;
        foreach (var file in files)
        {
            if (total <= maxBytes) break;
            if (keepPath is not null && string.Equals(file.FullName, keepPath, StringComparison.OrdinalIgnoreCase)) continue;
            try { var size = file.Length; file.Delete(); total -= size; deleted++; } catch { }
        }
        return deleted;
    }

    public async Task<string?> GetLatestVersionAsync(VersionScraperConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Url) || string.IsNullOrWhiteSpace(config.Pattern))
            return null;

        var url = await ResolveDownloadUrlAsync(config, ct);
        if (url is null) return null;

        var cacheDir = EnsureCacheDir();

        var fileName = ResolveFileName(url);
        var cachedPath = Path.Combine(cacheDir, fileName);
        TrimCache(cacheDir, MaxCacheBytes, cachedPath);

        // A fixed URL serves "latest" with no version in the path and a
        // hop-resolved build name repeats across point releases, so the cache
        // is revalidated on every check; only a newer release costs a download.
        await DownloadAsync(url, cachedPath, ct);
        if (!File.Exists(cachedPath)) return null;

        var version = config.Pattern.ToUpperInvariant() switch
        {
            "FILEVERSION" => ReadExeVersion(cachedPath, useFileVersion: true),
            "PRODUCTVERSION" => ReadExeVersion(cachedPath, useFileVersion: false),
            "MSIPRODUCTVERSION" => ReadMsiVersion(cachedPath),
            "ZIPMSIPRODUCTVERSION" => ReadZippedMsiVersion(cachedPath),
            "MSIXMANIFEST" => ReadMsixManifestVersion(cachedPath),
            _ => ReadExeVersion(cachedPath, useFileVersion: false)
        };

        return string.IsNullOrWhiteSpace(version) ? null : version.Trim();
    }

    /// <summary>
    /// The URL whose file carries the version: the configured URL, or with
    /// Hops the "url" capture of the crawl. Null when a hop fails to match.
    /// </summary>
    public static async Task<string?> ResolveDownloadUrlAsync(VersionScraperConfig config, CancellationToken ct = default,
        Func<string, CancellationToken, Task<bool>>? isPublished = null)
    {
        if (!string.IsNullOrWhiteSpace(config.ProbeFloor))
        {
            var build = await HeadProbeScraper.WalkBuildNumberAsync(config.Url, config.ProbeFloor, config.MaxVersionHops, isPublished, ct);
            return build is null ? null : HeadProbeScraper.BuildNumberUrl(config.Url, build.Value);
        }
        if (config.Hops is not { Count: > 0 })
            return string.IsNullOrWhiteSpace(config.Url) ? null : config.Url;

        var (_, url) = await ChainedHttpRegexScraper.CrawlAsync(config, ct);
        return string.IsNullOrWhiteSpace(url) ? null : url;
    }

    /// <summary>True when the download URL is discovered (hops or a build probe) rather than fixed.</summary>
    public static bool DiscoversUrl(VersionScraperConfig config) =>
        config.Hops is { Count: > 0 } || !string.IsNullOrWhiteSpace(config.ProbeFloor);

    /// <summary>
    /// Returns the cached installer path if the file exists, or null.
    /// Called by StagingService to reuse the downloaded file.
    /// </summary>
    public static string? GetCachedPath(string url)
    {
        var fileName = ResolveFileName(url);
        var path = Path.Combine(CacheDir, fileName);
        return File.Exists(path) ? path : null;
    }

    private static string ReadExeVersion(string exePath, bool useFileVersion)
    {
        var info = FileVersionInfo.GetVersionInfo(exePath);
        var version = useFileVersion ? info.FileVersion : info.ProductVersion;

        if (string.IsNullOrWhiteSpace(version))
            version = useFileVersion ? info.ProductVersion : info.FileVersion;

        // An installer can ship a version resource whose string table is empty
        // while its fixed block carries the four product parts.
        if (string.IsNullOrWhiteSpace(version))
            version = FixedBlockVersion(
                info.ProductMajorPart, info.ProductMinorPart, info.ProductBuildPart, info.ProductPrivatePart);

        if (string.IsNullOrWhiteSpace(version) && info.FileMajorPart > 0)
            version = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";

        return DottedVersion(version ?? "");
    }

    /// <summary>A version resource written with commas ("12, 3, 5143, 0") as the dotted version; other text as it is.</summary>
    public static string DottedVersion(string version) =>
        System.Text.RegularExpressions.Regex.IsMatch(version.Trim(), @"^\d+(\s*,\s*\d+)+$")
            ? System.Text.RegularExpressions.Regex.Replace(version.Trim(), @"\s*,\s*", ".")
            : version;

    /// <summary>
    /// The four fixed-block version parts as a dotted string. An unset block
    /// reads as 0.0.0.0 and yields an empty string rather than a false version.
    /// </summary>
    public static string FixedBlockVersion(int major, int minor, int build, int revision)
    {
        var version = $"{major}.{minor}.{build}.{revision}";
        return version == "0.0.0.0" ? "" : version;
    }

    private static string ReadMsixManifestVersion(string msixPath)
    {
        try
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(msixPath);
            var entry = zip.Entries.FirstOrDefault(e =>
                e.Name.Equals("AppxManifest.xml", StringComparison.OrdinalIgnoreCase));
            if (entry is null) return "";

            // A manifest is small; a larger entry is not read.
            var xml = System.Xml.Linq.XDocument.Parse(VendorLimits.ReadEntryText(entry, MaxManifestBytes));
            var ns = xml.Root?.GetDefaultNamespace();
            var identity = ns is not null
                ? xml.Root?.Element(ns + "Identity")
                : xml.Root?.Element("Identity");
            return identity?.Attribute("Version")?.Value ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>The ProductVersion of the one MSI inside a ZIP; empty when the ZIP holds none or more than one.</summary>
    private static string ReadZippedMsiVersion(string zipPath)
    {
        var copy = $"{zipPath}.{Guid.NewGuid():N}.msi";
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entries = zip.Entries.Where(e => e.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)).ToList();
                if (entries.Count != 1) return "";
                VendorLimits.CopyEntry(entries[0], copy, MaxCacheBytes);
            }
            return ReadMsiVersion(copy);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return "";
        }
        finally
        {
            TryDelete(copy);
        }
    }

    private static string ReadMsiVersion(string msiPath)
    {
        try
        {
            var service = new Services.MsiInspectionService();
            var props = service.ReadProperties(msiPath);
            return props.ProductVersion;
        }
        catch
        {
            return "";
        }
    }

    internal static string ResolveFileName(string url)
    {
        try
        {
            var uri = new Uri(url);
            var pathFile = Path.GetFileName(uri.AbsolutePath);
            // Two vendors can serve a file of one name (setup.exe), so the address is part of the name.
            if (!string.IsNullOrEmpty(pathFile) && pathFile.Contains('.'))
                return Services.SharedDownloadCache.Key(url, pathFile);
        }
        catch { }

        // string.GetHashCode differs in each process, so a later process could not find the file.
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..32].ToLowerInvariant();
        return $"download-{hash}.tmp";
    }

    /// <summary>Outcome of refreshing a cached download against the server's copy.</summary>
    public enum CacheRefresh
    {
        /// <summary>The server returned a body; the cache now holds it.</summary>
        Replaced,
        /// <summary>The server reported no change; the cached file is current.</summary>
        Current,
        /// <summary>The request failed; the cached file is kept.</summary>
        Kept
    }

    /// <summary>
    /// curl arguments for one download. With <paramref name="ifModifiedSincePath"/>
    /// the request is conditional on that file's timestamp, so an unchanged
    /// release answers 304 and writes no output file. The remote timestamp is
    /// kept on the downloaded file so the next condition stays exact.
    /// </summary>
    public static IReadOnlyList<string> BuildDownloadArguments(string outFile, string? ifModifiedSincePath)
    {
        string[] condition = string.IsNullOrEmpty(ifModifiedSincePath) ? [] : ["-z", ifModifiedSincePath];
        return ["-L", "--fail", "--silent", "--show-error", "--max-time", "120", "--max-filesize", MaxCacheBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-R", "-o", outFile, .. condition,
            "-A", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"];
    }

    /// <summary>
    /// Settles a conditional refresh: a body replaces the cache, no side file
    /// means the cached release is current, and a failed request keeps the
    /// cache rather than leaving the scrape without a file to read.
    /// </summary>
    public static CacheRefresh ApplyRefresh(string cachePath, string refreshPath, bool requestSucceeded)
    {
        if (!requestSucceeded)
        {
            TryDelete(refreshPath);
            return CacheRefresh.Kept;
        }

        if (File.Exists(refreshPath) && new FileInfo(refreshPath).Length > 0)
        {
            File.Move(refreshPath, cachePath, overwrite: true);
            return CacheRefresh.Replaced;
        }

        TryDelete(refreshPath);
        return CacheRefresh.Current;
    }

    private static Task DownloadAsync(string url, string outFile, CancellationToken ct) =>
        DownloadAsync(url, outFile, RunCurlAsync, ct);

    /// <summary>The curl run of a download: the arguments, the URL and the cancellation; true when curl ended with success.</summary>
    internal delegate Task<bool> CurlRunner(IReadOnlyList<string> arguments, string url, CancellationToken ct);

    // Two runs of one URL can finish together and both move a whole file onto the cache path. The second move can be
    // refused while the first one holds the file. One whole file at the cache path is what both runs need, so the
    // refusal is not an error when that file is there.
    private static void MoveIntoPlace(string partPath, string outFile)
    {
        try
        {
            File.Move(partPath, outFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!File.Exists(outFile) || new FileInfo(outFile).Length == 0) throw;
            System.Diagnostics.Trace.WriteLine($"The move of '{partPath}' onto '{outFile}' was refused ({ex.GetType().Name}: {ex.Message}); a whole file from another run is in place.");
        }
    }

    internal static async Task DownloadAsync(string url, string outFile, CurlRunner runCurl, CancellationToken ct)
    {
        // An empty cache file would otherwise be revalidated forever, since a
        // 304 keeps whatever is on disk.
        if (!File.Exists(outFile) || new FileInfo(outFile).Length == 0)
        {
            // The first download lands in a side file as well, so the cache path holds a whole file or
            // no file. Each download has its own side file, so two runs of one URL cannot overwrite each other.
            var partPath = $"{outFile}.{Guid.NewGuid():N}.part";
            DeleteStalePartFiles(outFile);
            TryDelete(outFile);
            try
            {
                if (await runCurl(BuildDownloadArguments(partPath, null), url, ct) && File.Exists(partPath) && new FileInfo(partPath).Length > 0)
                    MoveIntoPlace(partPath, outFile);
            }
            finally
            {
                TryDelete(partPath);
            }
            return;
        }

        // The refresh lands in a side file: a failed request cannot truncate the
        // cache, and a 304 leaves no side file at all.
        // A side file of its own for each run: two runs of one URL must not write one file.
        var refreshPath = $"{outFile}.{Guid.NewGuid():N}.refresh";
        DeleteStalePartFiles(outFile);
        bool succeeded;
        try
        {
            succeeded = await runCurl(BuildDownloadArguments(refreshPath, outFile), url, ct);
        }
        catch
        {
            TryDelete(refreshPath);
            throw;
        }
        ApplyRefresh(outFile, refreshPath, succeeded);
    }

    private static async Task<bool> RunCurlAsync(IReadOnlyList<string> arguments, string url, CancellationToken ct)
    {
        using var process = await CurlProcess.StartAsync(arguments, url, ct);

        // A cancel or a time limit ends curl at once; otherwise it keeps writing its file.
        try
        {
            await process.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(130), ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            try { process.Kill(true); } catch { }
            if (ex is OperationCanceledException) throw;
            return false;
        }

        return process.ExitCode == 0;
    }

    // A side file of a download or a refresh that a hard kill left behind is deleted after a day.
    private static void DeleteStalePartFiles(string outFile)
    {
        try
        {
            var folder = Path.GetDirectoryName(outFile);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            foreach (var suffix in new[] { ".part", ".refresh" })
                foreach (var stale in Directory.EnumerateFiles(folder, Path.GetFileName(outFile) + ".*" + suffix))
                    if (File.GetLastWriteTimeUtc(stale) < DateTime.UtcNow.AddDays(-1)) TryDelete(stale);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
