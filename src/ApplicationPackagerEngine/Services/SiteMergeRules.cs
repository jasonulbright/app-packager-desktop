using System.Text.Json;
using System.Text.Json.Nodes;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Which values of a site folder are only defaults. A default never wins over a value that the user chose in the single-site data,
/// and a default of the single-site data is never reported as a conflict.
/// </summary>
internal static class SiteMergeRules
{
    /// <summary>The share that a new installation shows before the user enters one.</summary>
    private const string PlaceholderShare = @"\\fileserver\sccm$";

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

    /// <summary>True when the value holds no choice of the user.</summary>
    public static bool IsDefault(string key, JsonNode? value)
    {
        var strict = KeepsFalse(key);
        var reduced = Reduce(value, strict);
        if (reduced is null) return true;
        switch (key)
        {
            case "FileShareRoot":
                return Is(reduced, PlaceholderShare);
            case "DiscoverySource":
                return Is(reduced, "SqlDatabase");
            case "Wsus":
                return reduced is JsonObject wsus && wsus.All(p => p.Key == "portnumber" || p.Key == "port" || (p.Key == "classification" && Is(p.Value, "Updates")));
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
    private static bool KeepsFalse(string key) => key is "SiteHygieneLive" or "Destinations" or "DefaultDestinations";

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
