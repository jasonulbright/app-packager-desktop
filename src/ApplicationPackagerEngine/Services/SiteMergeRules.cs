using System.Text.Json;
using System.Text.Json.Nodes;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Which values of a site folder are only defaults. A default never wins over a value that the user chose in the single-site data,
/// and a default of the single-site data is never reported as a conflict.
/// </summary>
internal static class SiteMergeRules
{
    /// <summary>The shares that an installation shows before the user enters one: the example of today and the example of the earlier versions.</summary>
    private static readonly string[] PlaceholderShares = [@"\\fileserver\ContentShare$", @"\\fileserver\sccm$"];

    private static readonly string[] HygieneViewState = ["TabLayout", "SelectedTab", "RelationsTab", "Sorts"];

    /// <summary>
    /// Equal as the apps read them: property names and the site code compare without regard to case, and a field that holds
    /// nothing equals an absent field.
    /// </summary>
    public static bool Equal(string key, JsonNode? left, JsonNode? right)
    {
        var strict = KeepsFalse(key);
        var a = Reduce(left, strict);
        var b = Reduce(right, strict);
        var text = SiteDataMigration.Canonical(a);
        var other = SiteDataMigration.Canonical(b);
        return string.Equals(text, other, key is "SiteCode" or "ProviderMachine" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>True when the value holds no choice of the user. This is the test for a value of the earlier data that must not win.</summary>
    public static bool IsDefault(string key, JsonNode? value)
    {
        var strict = KeepsFalse(key);
        var reduced = Reduce(value, strict);
        return reduced is null || IsPlaceholder(key, reduced);
    }

    /// <summary>
    /// True when a value of a site may give way to a value of the earlier data: it is absent or empty, or it is a placeholder that the app
    /// writes. A false or 0 is a choice of the user, also inside an object; the fields of an object are decided one by one.
    /// </summary>
    public static bool IsReplaceable(string key, JsonNode? value)
    {
        if (Reduce(value, keepFalse: true) is null) return true;
        return IsPlaceholder(key, Reduce(value, KeepsFalse(key)));
    }

    /// <summary>True for an object in which every field is empty, false or 0.</summary>
    public static bool IsAllOff(string key, JsonNode? value) => value is JsonObject && Reduce(value, KeepsFalse(key)) is null;

    /// <summary>
    /// True for a key that the app writes into the settings file of a site by itself, with no choice of the user: the site identity and the
    /// provider, the destination lists and the other One Click values at their defaults, and every default value. The SQL server, the database
    /// and the site code of the monitor can be typed by the user, so they count only when they hold what the earlier data holds (what the
    /// migration itself writes).
    /// </summary>
    public static bool IsWrittenByApp(string key, JsonNode? value, JsonNode? earlier)
    {
        if (key is "SiteCode" or "SMSProvider" or "ProviderMachine") return true;
        if (key is "DiscoverySqlServer" or "DiscoverySqlDatabase" or "CveMonitorSiteCode") return IsDefault(key, value) || Equal(key, value, earlier);
        if (key == "OneClick")
            return value is JsonObject oneClick && oneClick.All(p => p.Key.ToLowerInvariant() switch
            {
                "destinations" => Reduce(p.Value, keepFalse: true) is null,
                "defaultdestinations" => IsDefault("DefaultDestinations", p.Value),
                "action" => Reduce(p.Value, keepFalse: false) is null || Is(p.Value, "Report"),
                "defaultcadencedays" => Reduce(p.Value, keepFalse: false) is null || p.Value?.ToJsonString() == "7",
                "onexisting" => Reduce(p.Value, keepFalse: false) is null || Is(p.Value, "Skip"),
                _ => Reduce(p.Value, keepFalse: false) is null,
            });
        return IsDefault(key, value);
    }

    /// <summary>True for a value that holds an explicit false or 0 and nothing else: a flag that is off, alone or in an object.</summary>
    public static bool HasExplicitOff(JsonNode? value) => Reduce(value, keepFalse: true) is not null && Reduce(value, keepFalse: false) is null;

    /// <summary>True for a value that the app itself writes into a new settings file.</summary>
    private static bool IsPlaceholder(string key, JsonNode? reduced)
    {
        if (reduced is null) return false;
        var dot = key.IndexOf('.');
        var child = dot < 0 ? "" : key[(dot + 1)..].ToLowerInvariant();
        switch (dot < 0 ? key : key[..dot])
        {
            case "FileShareRoot":
                return PlaceholderShares.Any(share => Is(reduced, share));
            case "DiscoverySource":
                return Is(reduced, "SqlDatabase");
            case "Wsus":
                return child switch
                {
                    "" => reduced is JsonObject wsus && wsus.All(p => IsWsusDefault(p.Key, p.Value)),
                    _ => IsWsusDefault(child, reduced),
                };
            case "SiteHygiene":
                return reduced is JsonObject hygiene && hygiene.All(p => HygieneViewState.Contains(p.Key, StringComparer.OrdinalIgnoreCase));
            case "DefaultDestinations":
                return reduced is JsonObject flags && flags.All(p => p.Key switch
                {
                    "configmgr" => IsFlag(p.Value, true),
                    "wsus" or "intune" => IsFlag(p.Value, false),
                    _ => false,
                });
            default:
                return false;
        }
    }

    // The port and the classification that the app shows before the user chooses.
    private static bool IsWsusDefault(string name, JsonNode? value) => name.ToLowerInvariant() switch
    {
        "portnumber" or "port" => value is JsonValue v && v.ToJsonString() == "8530",
        "classification" => Is(value, "Updates"),
        _ => false,
    };

    /// <summary>True when the child fields of an object value merge one by one.</summary>
    public static bool MergesChildren(string key) => key is not ("DefaultDestinations" or "SiteHygiene");

    /// <summary>True when the file at a ring plan path is one of the two plans that the app writes into an empty folder, unchanged.</summary>
    public static bool IsUnchangedSeedPlan(string path)
    {
        try
        {
            if (new FileInfo(path).Length > RingPlanStore.MaxFileBytes) return false;
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject node || RingPlanStore.Parse(node).Plan is not { } plan) return false;
            return RingPlanStore.Seeds.Any(seed => seed.FileName.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)
                && seed.Name == plan.Name && seed.Description == plan.Description && seed.HoldLaterRings == plan.HoldLaterRings
                && seed.TimeBasedOn == plan.TimeBasedOn
                && seed.Rings.Select(r => RingPlanStore.RingJson(r).ToJsonString()).SequenceEqual(plan.Rings.Select(r => RingPlanStore.RingJson(r).ToJsonString())));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    // Keys where false is a choice of the user, not an empty value.
    private static bool KeepsFalse(string key) => (key.IndexOf('.') is var dot and >= 0 ? key[..dot] : key) is "SiteHygieneLive" or "Destinations" or "DefaultDestinations";

    private static bool Is(JsonNode? node, string text) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) && string.Equals(s.Trim(), text, StringComparison.OrdinalIgnoreCase);

    private static bool IsFlag(JsonNode? node, bool value) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b == value;

    /// <summary>The value with lower-case property names and without fields that hold nothing; null when nothing is left.</summary>
    private static JsonNode? Reduce(JsonNode? node, bool keepFalse)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var (name, child) in obj)
                    if (Reduce(child, keepFalse) is { } kept) result[name.ToLowerInvariant()] = kept;
                return result.Count == 0 ? null : result;
            case JsonArray array:
                if (array.Count == 0) return null;
                return new JsonArray(array.Select(c => Reduce(c, keepFalse)).ToArray());
            default:
                var kind = node.GetValueKind();
                if (kind == JsonValueKind.Null) return null;
                if (kind == JsonValueKind.String && string.IsNullOrWhiteSpace(node.GetValue<string>())) return null;
                if (!keepFalse && (kind == JsonValueKind.False || (kind == JsonValueKind.Number && node.ToJsonString() == "0"))) return null;
                return node.DeepClone();
        }
    }
}
