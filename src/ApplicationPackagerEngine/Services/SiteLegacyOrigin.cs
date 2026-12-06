using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The site that the single-site data belongs to when no site folder shows that APD copied it. A save with an active site writes
/// that site's code into the global settings.json, so the code there can name a site that the single-site data never came from.
/// </summary>
internal static partial class SiteLegacyOrigin
{
    /// <summary>The site of the data, or null when the files do not show it. Provider is set when the history names one for the site.</summary>
    internal sealed record Origin(string? SiteCode, string? Provider);

    /// <summary>Keys that only APD writes into the settings.json of a site.</summary>
    private static readonly string[] ApdSiteFileKeys = ["ProviderMachine", "OneClick", "DiscoverySource"];

    [GeneratedRegex("^CM_([A-Za-z0-9]{3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SiteDatabaseName();

    public static Origin Resolve(string settingsRoot, string legacyRoot, string dataRoot, string settingsCode, JsonObject settings)
    {
        var history = SiteHistoryContent.ConfigMgrSites(Path.Combine(legacyRoot, SiteHistoryDatabase.FileName));
        var site = SiteSettingsSplit.ReadObject(Path.Combine(SiteDataPaths.GetSiteFolder(settingsCode, dataRoot: dataRoot), SiteSettingsSplit.SettingsFileName));
        // With no APD save under the code, the code in settings.json is the one the user set for the single site.
        if (site is null || !ApdSiteFileKeys.Any(site.ContainsKey)) return For(settingsCode, history);

        var named = history.Select(h => h.SiteCode).Distinct().ToList();
        if (named.Count > 0)
        {
            if (named.Contains(settingsCode)) return For(settingsCode, history);
            return named.Count == 1 ? For(named[0], history) : new Origin(null, null);
        }

        var codes = new List<string>();
        if (Text(settings, "DiscoverySqlDatabase") is { } database && SiteDatabaseName().Match(database.Trim()) is { Success: true } match)
            codes.Add(match.Groups[1].Value.ToUpperInvariant());
        if (SiteSettingsSplit.ReadObject(Path.Combine(settingsRoot, "monitor-config.json")) is { } monitor
            && Text(monitor, "SiteCode") is { } monitored && SiteDataPaths.IsValidSiteCode(monitored))
            codes.Add(monitored.ToUpperInvariant());
        if (codes.Any(c => c != settingsCode)) return new Origin(null, null);
        if (codes.Count == 0 && SiteCatalog.List(dataRoot).Any(s => s.SiteCode != settingsCode)) return new Origin(null, null);
        return For(settingsCode, history);
    }

    /// <summary>The one provider that the earlier history names for a site, or null.</summary>
    public static string? ProviderOf(string legacyRoot, string siteCode) =>
        For(siteCode, SiteHistoryContent.ConfigMgrSites(Path.Combine(legacyRoot, SiteHistoryDatabase.FileName))).Provider;

    private static Origin For(string code, IReadOnlyList<(string SiteCode, string Provider)> history)
    {
        var providers = history.Where(h => h.SiteCode == code && h.Provider.Length > 0)
            .Select(h => h.Provider).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // The history stores keys in upper case; host names compare without regard to case.
        return new Origin(code, providers.Count == 1 ? providers[0].ToLowerInvariant() : null);
    }

    private static string? Text(JsonObject node, string name) =>
        node[name] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
