using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Services.Supersedence;

/// <summary>
/// Reads the version of an Intune Win32 app from its display name. Graph v1.0 has no display version on a Win32 app, and the title of
/// a package that supersedence applies to carries the version (the version in the title is locked on for it).
/// </summary>
public static partial class IntuneTitleVersion
{
    [GeneratedRegex(@"^(\s*\(\s*(?:x64|x86|arm64|amd64|arm|32-bit|64-bit)\s*\))*\s*-?\s*v?(?<version>\d+(\.\d+)*)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex VersionAfterTitle();

    [GeneratedRegex(@"(\s*\(\s*(?:x64|x86|arm64|amd64|arm|32-bit|64-bit)\s*\))+\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ArchitectureAtTheEnd();

    /// <summary>
    /// The version that follows the base title in the display name, with or without an architecture tag between them, or null when
    /// the name does not start with the base title or no version follows. An architecture tag at the end of the base title can stand
    /// after the version in the display name ("Name (x64)" in "Name - 1.0 (x64)").
    /// </summary>
    public static string? Read(string displayName, string baseTitle)
    {
        var name = (displayName ?? "").Trim();
        var title = ArchitectureAtTheEnd().Replace((baseTitle ?? "").Trim(), "").TrimEnd();
        if (title.Length == 0 || !name.StartsWith(title, StringComparison.OrdinalIgnoreCase)) return null;
        var match = VersionAfterTitle().Match(name[title.Length..]);
        return match.Success ? match.Groups["version"].Value : null;
    }
}
