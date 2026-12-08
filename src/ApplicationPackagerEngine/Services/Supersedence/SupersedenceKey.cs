using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Services.Supersedence;

/// <summary>
/// What finds the older version of an application on the site: the title without the version, the publisher and the architecture of the
/// payload. It is the same question that Check ConfigMgr asks (the title rule of <see cref="MecmApplicationTitleRule"/>), then the vendor
/// and the architecture are compared in <see cref="SupersedenceLookup.Choose"/>; nothing is written into the application to make it
/// findable. <see cref="Architecture"/> is x64, x86 or arm64, or empty when the manifest names none.
/// </summary>
public sealed record SupersedenceKey(string BaseTitle, string Publisher, string Architecture = "", IReadOnlyList<string>? EarlierPublishers = null,
    IReadOnlyList<string>? EarlierTitles = null)
{
    /// <summary>
    /// The base title that finds <paramref name="title"/> under the title rule: the base title, or a name that earlier releases published
    /// under. The longest one that matches wins, because the version follows the longest name ("Azure PowerShell (Az module, x64) - 16.0.0").
    /// Null when none matches.
    /// </summary>
    public string? BaseTitleFinding(string? title) =>
        SearchTitles.Where(candidate => MecmApplicationTitleRule.Matches(candidate, title)).OrderByDescending(candidate => candidate.Length).FirstOrDefault();

    /// <summary>Every title that the lookup searches for: the base title and the names of earlier releases.</summary>
    public IReadOnlyList<string> SearchTitles => [BaseTitle, .. (EarlierTitles ?? []).Where(t => !string.IsNullOrWhiteSpace(t))];

    /// <summary>True when <paramref name="vendor"/> is the publisher of this application, now or as an earlier release published it.</summary>
    public bool MatchesPublisher(string? vendor) =>
        VendorKey.Same(Publisher, vendor)
        || (EarlierPublishers ?? []).Any(earlier => !string.IsNullOrWhiteSpace(earlier) && VendorKey.Same(earlier, vendor));

    /// <summary>A release that the name carries as its month ("Microsoft Azure PowerShell - November 2026").</summary>
    private const string ReleaseMonthPattern = @"\s+-\s+(January|February|March|April|May|June|July|August|September|October|November|December)\s+20\d\d$";

    /// <summary>The key of a manifest: the application name with this release's version, or its release month, taken out. Null when no title is left.</summary>
    public static SupersedenceKey? For(StageManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.AppName)) return null;
        // The staged version, then the other version texts of the name (the payload ProductVersion, the first parts of the version), longest first.
        var baseTitle = manifest.AppName;
        try
        {
            foreach (var version in new[] { manifest.SoftwareVersion }.Concat(manifest.NameVersions ?? [])
                         .Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v.Length))
                baseTitle = ApplicationTitle.Resolve(baseTitle, version, TitleMode.NoVersion);
            if (string.IsNullOrWhiteSpace(manifest.SoftwareVersion)) baseTitle = ApplicationTitle.Resolve(baseTitle, "", TitleMode.NoVersion);
        }
        catch (InvalidOperationException) { return null; }
        var withoutMonth = Regex.Replace(baseTitle.Trim(), ReleaseMonthPattern, "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!string.IsNullOrWhiteSpace(withoutMonth)) baseTitle = withoutMonth;
        return string.IsNullOrWhiteSpace(baseTitle) ? null
            : new SupersedenceKey(baseTitle.Trim(), (manifest.Publisher ?? "").Trim(), TitleArchitecture.Normalize(manifest.Architecture) ?? "",
                manifest.EarlierPublishers, manifest.EarlierNames);
    }
}
