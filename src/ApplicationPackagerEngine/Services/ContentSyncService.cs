using System.Security.Cryptography;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Services;

/// <summary>Relative paths touched by one synchronization, by disposition.</summary>
public sealed class ContentSyncResult
{
    public List<string> Copied { get; } = [];
    public List<string> Refreshed { get; } = [];
    public List<string> Unchanged { get; } = [];

    /// <summary>True when the manifest carried no FileHashes (a pre-v3 stage).</summary>
    public bool UsedSourceHashes { get; init; }
}

/// <summary>
/// Mirrors a local stage onto the content share. Presence at the destination is not
/// proof of currency: re-staging the same SoftwareVersion after editing a wrapper
/// produces a file of the same name and a different body, so an existing destination
/// file is overwritten unless its length and last write time equal those of the source.
/// The copy keeps the source last write time, so a file that did not change is left
/// alone and a repackage stays off the wire. The copy never reads the content of a
/// file on the share; only <see cref="VerifyShare"/> does, and only when asked to.
/// </summary>
public static class ContentSyncService
{
    public const string ManifestFileName = "stage-manifest.json";

    /// <summary>Largest difference between two last write times that still counts as equal; file systems store them with different precision.</summary>
    public static readonly TimeSpan TimestampTolerance = TimeSpan.FromSeconds(2);

    private const long LargeFileBytes = 1024 * 1024;
    private const int ReadBufferBytes = 1024 * 1024;

    /// <summary>SHA-256 of one file as an uppercase hex string.</summary>
    public static string FileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>
    /// Verifies a tree against a manifest's integrity record. An empty list is a pass;
    /// a manifest with no FileHashes is a pre-v3 stage and passes without checking.
    /// A payload the manifest records as vendor-verified must still carry that digest.
    /// </summary>
    public static List<string> Verify(string root, StageManifest? manifest)
    {
        var problems = ManifestService.VerifyFileHashes(root, manifest?.FileHashes, ManifestFileName);
        if (manifest is not null) problems.AddRange(ManifestService.VerifyVendorDigests(manifest));
        return problems;
    }

    /// <summary>
    /// Copies files the destination lacks and refreshes those that differ in length or
    /// in last write time (more than <see cref="TimestampTolerance"/>) from the source.
    /// No file content is read, and the manifest is not consulted: a stage without
    /// FileHashes is compared the same way. The root stage-manifest.json is never
    /// copied; a manifest nested deeper is ordinary content.
    /// </summary>
    public static ContentSyncResult Sync(
        string localContentPath,
        string networkContentPath,
        StageManifest? manifest,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        var localRoot = Path.GetFullPath(localContentPath);
        if (!Directory.Exists(localRoot))
            throw new DirectoryNotFoundException($"Staged content not found: {localRoot}");

        var expected = BuildExpectedMap(manifest);
        var result = new ContentSyncResult { UsedSourceHashes = expected.Count == 0 };

        Directory.CreateDirectory(networkContentPath);

        var files = Directory.EnumerateFiles(localRoot, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();

            var relativePath = Path.GetRelativePath(localRoot, file);
            if (relativePath.Equals(ManifestFileName, StringComparison.OrdinalIgnoreCase))
                continue;

            var dest = Path.Combine(networkContentPath, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

            var source = new FileInfo(file);
            if (!File.Exists(dest))
            {
                CopyKeepingTimestamp(source, dest, overwrite: false);
                onProgress?.Invoke($"Copied to network: {relativePath}");
                result.Copied.Add(relativePath);
                continue;
            }

            var existing = new FileInfo(dest);
            if (existing.Length == source.Length
                && (existing.LastWriteTimeUtc - source.LastWriteTimeUtc).Duration() <= TimestampTolerance)
            {
                onProgress?.Invoke($"Already on network: {relativePath}");
                result.Unchanged.Add(relativePath);
            }
            else
            {
                CopyKeepingTimestamp(source, dest, overwrite: true);
                onProgress?.Invoke($"Refreshed on network: {relativePath}");
                result.Refreshed.Add(relativePath);
            }
        }

        return result;
    }

    /// <summary>
    /// The files under <paramref name="root"/> that the manifest does not list, with the
    /// same exclusion <see cref="Verify"/> applies; empty for a manifest without
    /// FileHashes or a folder that does not exist. A sync never removes them, so the
    /// verification after the sync would refuse them after the share was written.
    /// </summary>
    public static List<string> UnexpectedFiles(string root, StageManifest? manifest)
    {
        if (manifest?.FileHashes is not { Length: > 0 } || !Directory.Exists(root)) return [];
        var expected = BuildExpectedMap(manifest);
        var rootFull = Path.GetFullPath(root);
        return Directory.EnumerateFiles(rootFull, "*", SearchOption.AllDirectories)
            .Where(f => !string.Equals(Path.GetFileName(f), ManifestFileName, StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(rootFull, f))
            .Where(relative => !expected.ContainsKey(relative))
            .OrderBy(relative => relative, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Checks the content on the share against the manifest. Each expected file must exist with the
    /// recorded length, no unlisted file may remain, and a payload that the manifest records as
    /// vendor-verified must still carry that digest. With <paramref name="hashContent"/> clear the
    /// check reads no file content. With it set, each file is read once and its SHA-256 is compared
    /// with the manifest: the log gets one line for each file of 1 MiB or more, with its size, before
    /// the read, and one summary line for the smaller files. An entry without a SHA-256 is not read
    /// and is named in one warning. A mismatch is reported by relative path and the pass goes on, so
    /// the result names every file that differs. An empty list is a pass; a manifest without
    /// FileHashes passes without checking. <paramref name="openRead"/> opens a file of the share;
    /// the default is a sequential read of the file.
    /// </summary>
    public static List<string> VerifyShare(
        string root,
        StageManifest? manifest,
        bool hashContent,
        Action<string>? onProgress = null,
        CancellationToken ct = default,
        Func<string, Stream>? openRead = null)
    {
        var problems = new List<string>();
        if (manifest?.FileHashes is not { Length: > 0 } entries)
        {
            if (hashContent)
                onProgress?.Invoke("WARNING: Share content SHA-256: the stage manifest has no file hashes; no file on the share was read.");
            return problems;
        }
        openRead ??= OpenSequential;
        var buffer = new byte[ReadBufferBytes];

        var rootFull = Path.GetFullPath(root);
        var listed = new List<StageFileHash>(entries.Length);
        foreach (var entry in entries)
            if (!string.IsNullOrWhiteSpace(entry?.RelativePath)) listed.Add(entry);

        var smallCount = 0;
        var smallBytes = 0L;
        var withoutHash = 0;
        var position = 0;
        foreach (var entry in listed)
        {
            ct.ThrowIfCancellationRequested();
            position++;
            var relative = entry.RelativePath.TrimStart('\\', '/').Replace('/', '\\');
            var info = new FileInfo(Path.Combine(rootFull, relative));
            if (!info.Exists)
            {
                problems.Add($"missing: {relative}");
                continue;
            }
            if (HasRecordedLength(entry) && info.Length != entry.Size)
            {
                problems.Add($"length mismatch: {relative}");
                continue;
            }
            if (!hashContent) continue;
            if (string.IsNullOrWhiteSpace(entry.Sha256))
            {
                withoutHash++;
                continue;
            }

            if (info.Length >= LargeFileBytes)
                onProgress?.Invoke($"Share content SHA-256: [{position}/{listed.Count}] {relative} ({FormatSize(info.Length)})");
            else
            {
                smallCount++;
                smallBytes += info.Length;
            }

            string actual;
            try { actual = HashStream(openRead(info.FullName), buffer, ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"unreadable: {relative} ({ex.Message})");
                continue;
            }
            if (!string.Equals(actual, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                problems.Add($"hash mismatch: {relative}");
        }

        if (smallCount > 0)
            onProgress?.Invoke($"Share content SHA-256: {smallCount} file(s) under 1 MiB, {FormatSize(smallBytes)} in total");
        if (withoutHash > 0)
            onProgress?.Invoke($"WARNING: Share content SHA-256: {withoutHash} file(s) have no SHA-256 in the stage manifest and were not read.");

        problems.AddRange(UnexpectedFiles(rootFull, manifest).Select(f => $"unexpected file: {f}"));
        problems.AddRange(ManifestService.VerifyVendorDigests(manifest));
        return problems;
    }

    /// <summary>
    /// A manifest written before the size was recorded reads as 0 for every file; a 0 counts as a
    /// recorded length only for the empty file, whose SHA-256 is known.
    /// </summary>
    private static bool HasRecordedLength(StageFileHash entry) =>
        entry.Size > 0 || string.Equals(entry.Sha256?.Trim(), EmptyFileSha256, StringComparison.OrdinalIgnoreCase);

    private const string EmptyFileSha256 = "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855";

    /// <summary>The reads go into the buffer of the pass, so the stream needs no buffer of its own.</summary>
    private static FileStream OpenSequential(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, FileOptions.SequentialScan);

    /// <summary>Hashes the stream to its end in blocks and closes it; the token is checked before each block.</summary>
    private static string HashStream(Stream stream, byte[] buffer, CancellationToken ct)
    {
        using (stream)
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            int read;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                hash.AppendData(buffer, 0, read);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
    }

    private static string FormatSize(long bytes)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (bytes >= 1L << 30) return ((double)bytes / (1L << 30)).ToString("N2", invariant) + " GiB";
        if (bytes >= 1L << 20) return ((double)bytes / (1L << 20)).ToString("N1", invariant) + " MiB";
        if (bytes >= 1L << 10) return ((double)bytes / (1L << 10)).ToString("N1", invariant) + " KiB";
        return bytes.ToString(invariant) + " bytes";
    }

    /// <summary>
    /// Copies a file and gives the copy the last write time of the source, which is the
    /// time that the next sync compares. A share that refuses the time leaves the copy
    /// with its own time, and the next sync copies the file again. A copy keeps the
    /// attributes of its source, and Windows refuses to overwrite a read-only or hidden
    /// file: both are cleared on an existing copy, and the new copy is not read-only.
    /// </summary>
    private static void CopyKeepingTimestamp(FileInfo source, string dest, bool overwrite)
    {
        if (overwrite) ClearAttributes(dest, FileAttributes.ReadOnly | FileAttributes.Hidden);
        File.Copy(source.FullName, dest, overwrite);
        try
        {
            ClearAttributes(dest, FileAttributes.ReadOnly);
            File.SetLastWriteTimeUtc(dest, source.LastWriteTimeUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void ClearAttributes(string path, FileAttributes unwanted)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & unwanted) != 0) File.SetAttributes(path, attributes & ~unwanted);
    }

    private static Dictionary<string, string> BuildExpectedMap(StageManifest? manifest)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest?.FileHashes ?? [])
        {
            if (string.IsNullOrWhiteSpace(entry?.RelativePath)) continue;
            map[entry.RelativePath.TrimStart('\\', '/').Replace('/', '\\')] = entry.Sha256 ?? "";
        }
        return map;
    }
}
