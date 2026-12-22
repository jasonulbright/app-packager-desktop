using System.IO.Compression;
using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// A ZIP whose extracted tree is the installed product. Install extracts it
/// into the parent of InstallDir after removing any earlier copy; uninstall
/// removes InstallDir.
/// </summary>
public static class ZipPayload
{
    /// <summary>
    /// Checks the ZIP against the definition and returns the entry tokens.
    /// Every entry must resolve under the InstallDir folder: extraction
    /// targets the parent folder, so an entry outside it would land beside
    /// the product and survive uninstall.
    /// </summary>
    public static Dictionary<string, string> Inspect(string zipPath, ZipPayloadConfig config)
    {
        var top = TopFolder(config);
        using var zip = ZipFile.OpenRead(zipPath);
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();

        var parent = Path.GetDirectoryName(config.InstallDir.TrimEnd('\\', '/'))!;
        // A flat ZIP extracts into InstallDir itself: each entry is checked as if the top folder held it.
        var outside = names.FirstOrDefault(n => config.FlatExtract
            ? !IsPlainRelative(n) || !IsContained(parent, top, top + "/" + n)
            : !IsContained(parent, top, n));
        if (outside is not null)
            throw new InvalidOperationException($"ZIP entry '{outside}' is outside the {top} folder the install extracts: {Path.GetFileName(zipPath)}");

        foreach (var required in config.RequiredEntries)
        {
            if (!names.Contains(required.Replace('\\', '/'), StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"The ZIP has no {required}: {Path.GetFileName(zipPath)}");
        }

        var tokens = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, pattern) in config.EntryTokens)
        {
            string? value = null;
            foreach (var entry in names)
            {
                var m = Scrapers.VendorLimits.Match(entry, pattern);
                if (m.Success && m.Groups.Count > 1) value = m.Groups[1].Value;
            }
            tokens[name] = value ?? throw new InvalidOperationException(
                $"No ZIP entry matches the {name} pattern '{pattern}': {Path.GetFileName(zipPath)}");
        }
        return tokens;
    }

    /// <summary>The most entries that the stage extracts from a vendor ZIP.</summary>
    public const int MaxExtractEntries = 20_000;

    /// <summary>The most expanded bytes that the stage extracts from a vendor ZIP: 4 GiB.</summary>
    public const long MaxExtractBytes = 4L * 1024 * 1024 * 1024;

    private const int MaxExtractRatio = 1000;

    /// <summary>
    /// Extracts a vendor ZIP into <paramref name="destination"/> with every read bounded: the entry count, the expanded size of
    /// all entries, and the ratio of expanded to compressed bytes. The bytes that the stream produces are counted, not the sizes
    /// that the ZIP declares. An entry whose path leaves the folder, names a stream or is a link refuses the extraction. A ZIP
    /// that passes a limit throws <see cref="InstallerAnalysisException"/>; the files written so far stay for the caller to delete.
    /// </summary>
    public static void ExtractBounded(string zipPath, string destination, int maxEntries = MaxExtractEntries, long maxBytes = MaxExtractBytes)
    {
        var root = Path.GetFullPath(destination).TrimEnd('\\') + "\\";
        Directory.CreateDirectory(root);
        using var zip = BoundedZip.Open(zipPath, maxEntries, "extracted");
        long used = 0;
        foreach (var entry in zip.Entries(maxEntries))
        {
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', '\\')));
            if (entry.FullName.Contains(':') || !target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"ZIP entry '{entry.FullName}' is outside the extract folder: {Path.GetFileName(zipPath)}");
            if (BoundedZip.IsDirectory(entry))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                used += BoundedZip.Copy(entry, output, maxBytes - used, MaxExtractRatio, CancellationToken.None);
            // The time of the entry stays on the file, as with ZipFile.ExtractToDirectory.
            File.SetLastWriteTimeUtc(target, entry.LastWriteTime.UtcDateTime);
        }
    }

    /// <summary>Extracts one entry to <paramref name="destination"/>; false when the ZIP lacks it.</summary>
    public static bool ExtractEntry(string zipPath, string entryName, string destination)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.GetEntry(entryName.Replace('\\', '/'));
        if (entry is null) return false;
        entry.ExtractToFile(destination, overwrite: true);
        return true;
    }

    /// <summary>True for an entry name that is not rooted, has no drive or stream colon and no ".." segment.</summary>
    private static bool IsPlainRelative(string entryName)
    {
        var name = entryName.Replace('/', '\\');
        return name.Length > 0 && !name.Contains(':') && !name.StartsWith('\\') && !name.Split('\\').Contains("..");
    }

    public static void GenerateWrappers(WrapperGeneratorService wrappers, string outputPath, string zipFileName,
        ZipPayloadConfig config, string? version = null)
    {
        var installDir = PowerShellLiteral.EscapeSingleQuoted(config.InstallDir.TrimEnd('\\'));
        var flat = config.FlatExtract;
        var marker = string.IsNullOrWhiteSpace(config.VersionRegistryKey) ? null
            : PowerShellLiteral.EscapeSingleQuoted(@"HKLM:\" + config.VersionRegistryKey.Trim('\\'));
        if (marker is not null && string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException("ZipPayload.VersionRegistryKey needs the staged version.");
        var leaf = PowerShellLiteral.EscapeSingleQuoted(TopFolder(config));
        // Every entry is checked before anything is removed or extracted: the
        // extraction root is the parent folder, and Windows PowerShell 5.1 keeps
        // entries inside that root only. An earlier version is removed first:
        // extracting over it would leave its plugins beside the new ones.
        var install = JoinLines(
            "$ErrorActionPreference = 'Stop'",
            $"$zipPath = Join-Path $PSScriptRoot '{PowerShellLiteral.EscapeSingleQuoted(zipFileName)}'",
            $"$installDir = '{installDir}'",
            "try {",
            "    Add-Type -AssemblyName System.IO.Compression.FileSystem",
            "    $parent = [System.IO.Path]::GetFullPath((Split-Path -Path $installDir -Parent)).TrimEnd('\\') + '\\'",
            "    $root = [System.IO.Path]::GetFullPath($installDir).TrimEnd('\\') + '\\'",
            "    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)",
            "    try {",
            "        foreach ($entry in $zip.Entries) {",
            "            $name = $entry.FullName.Replace('/', '\\')",
            "            $full = $null",
            "            if (-not ($name.Contains(':') -or $name.StartsWith('\\') -or ($name.Split('\\') -contains '..'))) {",
            flat
                ? $"                $full = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($parent, '{leaf}', $name))"
                : "                $full = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($parent, $name))",
            "            }",
            "            if ($null -eq $full -or -not $full.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {",
            "                [Console]::Error.WriteLine(\"ZIP entry '$($entry.FullName)' is outside $installDir; nothing was changed.\")",
            "                exit 1",
            "            }",
            "        }",
            "    }",
            "    finally { $zip.Dispose() }",
            "    if (Test-Path -LiteralPath $installDir) { Remove-Item -LiteralPath $installDir -Recurse -Force }",
            flat
                ? "    [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $installDir)"
                : "    [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, (Split-Path -Path $installDir -Parent))",
            marker is null ? null : $"    New-Item -Path '{marker}' -Force -ErrorAction Stop | Out-Null",
            marker is null ? null : $"    New-ItemProperty -Path '{marker}' -Name Version -Value '{PowerShellLiteral.EscapeSingleQuoted(version!)}' -PropertyType String -Force -ErrorAction Stop | Out-Null",
            "    exit 0",
            "}",
            "catch {",
            "    Write-Error $_.Exception.Message",
            "    exit 1",
            "}");

        var uninstall = JoinLines(
            "$ErrorActionPreference = 'Stop'",
            $"$installDir = '{installDir}'",
            "try {",
            "    if (Test-Path -LiteralPath $installDir) { Remove-Item -LiteralPath $installDir -Recurse -Force }",
            marker is null ? null : $"    if (Test-Path -LiteralPath '{marker}') {{ Remove-Item -LiteralPath '{marker}' -Recurse -Force }}",
            "    exit 0",
            "}",
            "catch {",
            "    Write-Error $_.Exception.Message",
            "    exit 1",
            "}");

        wrappers.WriteWrappers(outputPath, install, uninstall);
    }

    /// <summary>Joins script lines with CRLF and leaves out a null line.</summary>
    private static string JoinLines(params string?[] lines) => string.Join("\r\n", lines.OfType<string>());

    /// <summary>The InstallDir leaf, which the ZIP's single top folder must carry.</summary>
    public static string TopFolder(ZipPayloadConfig config)
    {
        var dir = config.InstallDir.TrimEnd('\\', '/');
        var leaf = Path.GetFileName(dir);
        if (string.IsNullOrWhiteSpace(leaf) || string.IsNullOrWhiteSpace(Path.GetDirectoryName(dir)))
            throw new InvalidOperationException($"ZipPayload.InstallDir must be a folder below a drive root or folder: '{config.InstallDir}'");
        return leaf;
    }

    /// <summary>
    /// True when the entry resolves under &lt;parent&gt;\&lt;top&gt;\. A rooted name, a ".."
    /// segment or a colon (drive or alternate data stream) is refused before it is resolved.
    /// </summary>
    public static bool IsContained(string parent, string top, string entryName)
    {
        var name = entryName.Replace('/', '\\');
        if (name.Length == 0 || name.Contains(':') || name.StartsWith('\\') || name.Split('\\').Contains(".."))
            return false;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(parent, top))) + "\\";
        var full = Path.GetFullPath(Path.Combine(parent, name));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
