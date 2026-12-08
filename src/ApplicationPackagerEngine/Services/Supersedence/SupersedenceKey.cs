using System.Text.RegularExpressions;
using ApplicationPackagerEngine.Models;

namespace ApplicationPackagerEngine.Services.Supersedence;

/// <summary>
/// What finds the older version of an application on the site: the title without the version, the publisher and the architecture of the
/// payload. It is the same question that Check ConfigMgr asks (the title rule of <see cref="MecmApplicationTitleRule"/>), then the vendor
/// and the architecture are compared in <see cref="SupersedenceLookup.Choose"/>; nothing is written into the application to make it
/// findable. <see cref="Architecture"/> is x64, x86 or arm64, or empty when the manifest names none.
/// </summary>
public sealed record SupersedenceKey(string BaseTitle, string Publisher, string Architecture = "", IReadOnlyList<string>? EarlierPublishers = null)
{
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
        string baseTitle;
        try { baseTitle = ApplicationTitle.Resolve(manifest.AppName, manifest.SoftwareVersion, TitleMode.NoVersion); }
        catch (InvalidOperationException) { return null; }
        var withoutMonth = Regex.Replace(baseTitle.Trim(), ReleaseMonthPattern, "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!string.IsNullOrWhiteSpace(withoutMonth)) baseTitle = withoutMonth;
        return string.IsNullOrWhiteSpace(baseTitle) ? null
            : new SupersedenceKey(baseTitle.Trim(), (manifest.Publisher ?? "").Trim(), TitleArchitecture.Normalize(manifest.Architecture) ?? "",
                manifest.EarlierPublishers);
    }
}
