using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services.Workbench;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Where the .intunewin of a staged content folder lives, and whether an
/// existing one still matches the stage. The file sits beside the content
/// folder as &lt;AppName&gt;-&lt;SoftwareVersion&gt;.intunewin.
/// </summary>
public static class IntuneWinArtifact
{
    public static string FileName(StageManifest manifest)
    {
        var raw = $"{manifest.AppName}-{manifest.SoftwareVersion}";
        foreach (var c in Path.GetInvalidFileNameChars())
            raw = raw.Replace(c, '_');
        return raw.Replace(' ', '_') + ".intunewin";
    }

    public static string ShareFileName(StageManifest manifest, string? layout, string? configMgrContentPath = null)
    {
        var profile = ProfileContentScope.ForManifest(manifest);
        if (!string.IsNullOrWhiteSpace(configMgrContentPath))
        {
            var versionFolder = Path.GetFileName(Path.TrimEndingDirectorySeparator(configMgrContentPath));
            var contentBaseName = ContentLayouts.IsFlat(layout)
                ? versionFolder
                : Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(configMgrContentPath))) is { Length: > 0 } appFolder
                    ? $"{appFolder}-{versionFolder}"
                    : versionFolder;
            if (!string.IsNullOrWhiteSpace(profile.Suffix)
                && !contentBaseName.EndsWith("-" + profile.Suffix, StringComparison.OrdinalIgnoreCase))
                contentBaseName += "-" + profile.Suffix;
            return contentBaseName + ".intunewin";
        }
        if (ContentLayouts.IsFlat(layout))
        {
            var vendor = MecmTarget.SanitizeFolderNamePublic(manifest.VendorFolder ?? manifest.Publisher);
            var app = manifest.DisplayName ?? manifest.AppName;
            return ContentLayouts.FlatFolderName(vendor, app, profile.ScopedVersionFolder(manifest.SoftwareVersion)) + ".intunewin";
        }
        var baseName = Path.GetFileNameWithoutExtension(FileName(manifest));
        if (!string.IsNullOrWhiteSpace(profile.Suffix)) baseName += "-" + profile.Suffix;
        foreach (var c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');
        return baseName.Replace(' ', '_') + ".intunewin";
    }

    /// <summary>The folder the content prep tool writes to: the parent of the staged content folder.</summary>
    public static string OutputFolder(string stagedContentPath) =>
        Path.GetDirectoryName(stagedContentPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        ?? throw new InvalidOperationException($"Staged content folder has no parent: {stagedContentPath}");

    public static string PathFor(StageManifest manifest, string stagedContentPath) =>
        Path.Combine(OutputFolder(stagedContentPath), FileName(manifest));

    /// <summary>The network artifact sits beside the ConfigMgr version folder, never inside its deployable content.</summary>
    public static string NetworkPathFor(string networkContentPath, string artifactFileName)
    {
        if (string.IsNullOrWhiteSpace(artifactFileName) || Path.GetFileName(artifactFileName) != artifactFileName)
            throw new ArgumentException("An Intune artifact must use one plain file name.", nameof(artifactFileName));
        var parent = Path.GetDirectoryName(Path.GetFullPath(networkContentPath));
        if (string.IsNullOrWhiteSpace(parent)) throw new ArgumentException("The ConfigMgr content folder has no parent.", nameof(networkContentPath));
        return Path.Combine(parent, artifactFileName);
    }

    /// <summary>Copies the archive beside the ConfigMgr source and replaces an older archive only after a full copy.</summary>
    public static string CopyToNetwork(string sourcePath, string networkContentPath, string? shareFileName = null)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("The Intune artifact does not exist.", sourcePath);
        var destination = NetworkPathFor(networkContentPath, shareFileName ?? Path.GetFileName(sourcePath));
        return CopyToPath(sourcePath, destination);
    }

    public static string CopyToPath(string sourcePath, string destination)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("The Intune artifact does not exist.", sourcePath);
        if (string.IsNullOrWhiteSpace(destination)) throw new ArgumentException("The destination path is required.", nameof(destination));
        destination = Path.GetFullPath(destination);
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(sourcePath, temporary, overwrite: false);
            File.Move(temporary, destination, overwrite: true);
            return destination;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>
    /// The .intunewin of this stage when one exists and was written after the
    /// stage manifest; null otherwise. An older file belongs to an earlier
    /// stage of the same version and is rebuilt.
    /// </summary>
    public static string? Reusable(StageManifest manifest, string stagedContentPath)
    {
        var path = PathFor(manifest, stagedContentPath);
        var manifestPath = Path.Combine(stagedContentPath, "stage-manifest.json");
        if (!File.Exists(path) || !File.Exists(manifestPath)) return null;
        return File.GetLastWriteTimeUtc(path) > File.GetLastWriteTimeUtc(manifestPath) ? path : null;
    }
}
