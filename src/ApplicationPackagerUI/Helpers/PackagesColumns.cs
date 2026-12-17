using ApplicationPackagerUI.Models;

namespace ApplicationPackagerUI.Helpers;

/// <summary>
/// The columns of the Packages grid that the Columns menu offers (overhaul V1, section 2.1). The select box, the icon and the Application
/// column are always shown. A new install shows the compact set. A settings file of an earlier build that hid columns keeps that choice.
/// Source and Intune show only while they have data and the operator chose them. The five debug columns also show while Show debug
/// columns is on.
/// </summary>
public static class PackagesColumns
{
    public const string ConfigMgrVersion = "ConfigMgr Version";

    /// <summary>
    /// The header that "ConfigMgr version" had before. The hidden list and the saved layout keep this name, so an earlier build that
    /// reads the same file keeps the choices of the operator.
    /// </summary>
    private const string FormerConfigMgrVersion = "Current (ConfigMgr)";

    public const string LatestVersion = "Latest Version";
    public const string CvesChecked = "CVEs Checked (UTC)";
    public const string CveCheck = "CVE Check";
    public const string InLatest = "In Latest";
    public const string NvdUpdated = "NVD Updated";

    // The names that release 2026.1215.79 saved. The settings file keeps them.
    private const string StoredConfigMgrVersion = "ConfigMgr version";
    private const string StoredLatestVersion = "Latest version";
    private const string StoredCvesChecked = "CVEs checked (UTC)";
    private const string StoredCveCheck = "CVE check";
    private const string StoredInLatest = "In latest";
    private const string StoredNvdUpdated = "NVD updated";

    // The headers that two more columns had before the labels of the mock. The saved lists and layouts keep the former names.
    private const string FormerLatestVersion = "Latest";

    /// <summary>The columns that an earlier build can hide, by the names it knows.</summary>
    private static readonly IReadOnlyList<string> FormerToggleable =
        ["Vendor", FormerConfigMgrVersion, "Latest", "CVEs", "Max CVSS", "KEV", StoredInLatest, "Newest CVE"];

    public static readonly IReadOnlyList<string> Debug = ["CMName", "Script", "Max EPSS", NvdUpdated, CvesChecked];

    /// <summary>The entries of the Columns menu, in menu order.</summary>
    public static readonly IReadOnlyList<string> Toggleable =
    [
        "Vendor", "Source", ConfigMgrVersion, LatestVersion, "Status", CveCheck,
        "CVEs", "Max CVSS", "KEV", InLatest, "Newest CVE", "Max EPSS", NvdUpdated, CvesChecked,
        "Intune", "CMName", "Script"
    ];

    /// <summary>The columns of the mock: of a new install, and of the Compact view entry.</summary>
    public static readonly IReadOnlyList<string> Compact = ["Vendor", ConfigMgrVersion, LatestVersion, "Status", CveCheck];

    /// <summary>The columns that the grid showed before the compact set existed.</summary>
    public static readonly IReadOnlyList<string> Legacy =
        ["Vendor", "Source", ConfigMgrVersion, LatestVersion, "Status", "CVEs", "Max CVSS", "KEV", InLatest, "Newest CVE", "Intune"];

    public static string Rename(string header) => header switch
    {
        FormerConfigMgrVersion => ConfigMgrVersion,
        FormerLatestVersion => LatestVersion,
        StoredConfigMgrVersion => ConfigMgrVersion,
        StoredLatestVersion => LatestVersion,
        StoredCvesChecked => CvesChecked,
        StoredCveCheck => CveCheck,
        StoredInLatest => InLatest,
        StoredNvdUpdated => NvdUpdated,
        _ => header
    };

    private static string FormerName(string header) => header switch
    {
        ConfigMgrVersion => FormerConfigMgrVersion,
        LatestVersion => FormerLatestVersion,
        _ => StoredName(header)
    };

    private static string StoredName(string header) => header switch
    {
        ConfigMgrVersion => StoredConfigMgrVersion,
        LatestVersion => StoredLatestVersion,
        CvesChecked => StoredCvesChecked,
        CveCheck => StoredCveCheck,
        InLatest => StoredInLatest,
        NvdUpdated => StoredNvdUpdated,
        _ => header
    };

    /// <summary>The chosen columns of a saved list, in menu order; an unknown column is dropped. No saved list is the set from before.</summary>
    public static IReadOnlyList<string> Shown(IEnumerable<string>? saved)
    {
        if (saved is null) return Legacy;
        var chosen = new HashSet<string>(saved.Select(Rename), StringComparer.Ordinal);
        return Toggleable.Where(chosen.Contains).ToList();
    }

    /// <summary>The saved list after one column was shown or hidden.</summary>
    public static string[] With(IEnumerable<string>? saved, string header, bool visible)
    {
        var chosen = new HashSet<string>(Shown(saved), StringComparer.Ordinal);
        if (Toggleable.Contains(header, StringComparer.Ordinal))
        {
            if (visible) chosen.Add(header);
            else chosen.Remove(header);
        }
        return Toggleable.Where(chosen.Contains).ToArray();
    }

    /// <summary>Saves the chosen columns, and the hidden list that an earlier build reads.</summary>
    public static void Store(AppSettings settings, IReadOnlyList<string> shown)
    {
        settings.PackagesShownColumns = shown.Select(StoredName).ToArray();
        settings.PackagesHiddenColumns = FormerToggleable.Where(h => !shown.Contains(Rename(h))).ToArray();
    }

    /// <summary>The saved layout with the names of this build.</summary>
    public static PackagesColumnLayout? ReadLayout(PackagesColumnLayout? stored) => WithIds(stored, Rename);

    /// <summary>The layout as it is saved, with the names that an earlier build reads.</summary>
    public static PackagesColumnLayout? StoredLayout(PackagesColumnLayout? layout) =>
        WithIds(layout, FormerName);

    private static PackagesColumnLayout? WithIds(PackagesColumnLayout? layout, Func<string, string> name) => layout is null ? null : new()
    {
        Columns = (layout.Columns ?? []).Where(c => c?.Id is not null)
            .Select(c => new PackagesColumnState { Id = name(c.Id), Width = c.Width }).ToList(),
        SortId = name(layout.SortId ?? ""),
        SortDescending = layout.SortDescending
    };

    /// <summary>
    /// Stores the choice of columns once. A file of an earlier build that hid columns keeps that choice: the columns that the build showed,
    /// without the hidden ones. A file with no hidden column holds no choice, so it gets the columns of the mock; the other columns stay in
    /// the Columns menu. True when the settings changed.
    /// </summary>
    public static bool Migrate(AppSettings settings, bool newInstall)
    {
        if (settings.PackagesShownColumns is not null) return false;
        _ = newInstall;
        var hidden = (settings.PackagesHiddenColumns ?? []).Select(Rename).ToHashSet(StringComparer.Ordinal);
        Store(settings, hidden.Count == 0 ? Compact : Shown(Legacy.Where(h => !hidden.Contains(h))));
        return true;
    }
}
