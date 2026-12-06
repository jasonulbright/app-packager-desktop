using System.Text;
using System.Text.Json.Nodes;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// Messages about the user's data that are shown once. A message stays pending in the data root until the window showed it, so a
/// command-line run before the next start of the window does not consume it. The same message is not added again.
/// </summary>
internal static class SiteDataNotices
{
    public const string FileName = "apd-data-notices.json";

    private static string PathOf(string dataRoot) => Path.Combine(dataRoot, FileName);

    public static void Add(string dataRoot, string id, string text)
    {
        var node = Read(dataRoot);
        var pending = (JsonArray)node["pending"]!;
        if (((JsonArray)node["shown"]!).Any(s => (string?)s == id) || pending.Any(p => (string?)p!["id"] == id)) return;
        pending.Add(new JsonObject { ["id"] = id, ["text"] = text });
        Write(dataRoot, node);
    }

    /// <summary>The messages that wait to be shown, each with its id.</summary>
    public static IReadOnlyList<(string Id, string Text)> Pending(string dataRoot) =>
        ((JsonArray)Read(dataRoot)["pending"]!)
            .Select(p => ((string?)p?["id"], (string?)p?["text"]))
            .Where(p => p.Item1 is not null && p.Item2 is not null)
            .Select(p => (p.Item1!, p.Item2!))
            .ToList();

    /// <summary>Marks messages as shown. With no ids, every pending message; with ids, only those, so a message added meanwhile stays pending.</summary>
    public static void Acknowledge(string dataRoot, IEnumerable<string>? ids = null)
    {
        var node = Read(dataRoot);
        var pending = (JsonArray)node["pending"]!;
        if (pending.Count == 0) return;
        var only = ids?.ToHashSet(StringComparer.Ordinal);
        var shown = (JsonArray)node["shown"]!;
        var left = new JsonArray();
        foreach (var entry in pending.ToList())
        {
            var id = (string?)entry?["id"];
            if (only is not null && (id is null || !only.Contains(id)))
            {
                left.Add(entry!.DeepClone());
                continue;
            }
            if (id is not null && !shown.Any(s => (string?)s == id)) shown.Add(id);
        }
        node["pending"] = left;
        Write(dataRoot, node);
    }

    private static JsonObject Read(string dataRoot)
    {
        var node = SiteSettingsSplit.ReadObject(PathOf(dataRoot)) ?? new JsonObject();
        if (node["pending"] is not JsonArray) node["pending"] = new JsonArray();
        if (node["shown"] is not JsonArray) node["shown"] = new JsonArray();
        return node;
    }

    private static void Write(string dataRoot, JsonObject node)
    {
        Directory.CreateDirectory(dataRoot);
        var path = PathOf(dataRoot);
        var temp = path + ".tmp";
        File.WriteAllText(temp, SiteDataMigration.ToStable(node), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
