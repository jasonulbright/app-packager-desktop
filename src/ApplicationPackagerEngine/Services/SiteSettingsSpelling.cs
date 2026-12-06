using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The spelling of a property name in the site settings file that the PowerShell app and this app share. The PowerShell app writes
/// ContentDistribution.DPGroupName; this app reads ContentDistribution.DpGroupName, and the JSON reader of this app is case sensitive.
/// <para>
/// The rule: a value that is present under either spelling is read. When both spellings are present and differ, the spelling of
/// this app wins, and the value of the PowerShell app is written to the list of what both copies hold (<see cref="SiteStartup.KeptListFileName"/>,
/// the list of the copy of the earlier data into a site). The site settings file has one time of writing for the whole file and none for a
/// single value, so there is no time to compare and the latest write cannot decide.
/// </para>
/// </summary>
public static class SiteSettingsSpelling
{
    /// <summary>The property names of ContentDistribution as this app writes them. A test checks the list against the settings model.</summary>
    public static readonly IReadOnlyList<string> ContentDistributionNames =
    [
        "AutoDistribute", "DpGroupName", "DeployToTestCollection", "TestCollectionName", "TestCollectionIsUser",
        "CreateTestCollectionIfMissing", "VerifyShareContent",
    ];

    /// <summary>A value that is present under two spellings with two values. <paramref name="Kept"/> is the value in use, <paramref name="Other"/> the value that was left.</summary>
    public sealed record Difference(string Name, string Kept, string Other);

    /// <summary>
    /// Moves every property of ContentDistribution whose name differs from the name of this app only in case to the name of this app.
    /// Returns the properties that held another value than the name of this app.
    /// </summary>
    public static IReadOnlyList<Difference> Normalize(JsonObject settings)
    {
        var differences = new List<Difference>();
        if (settings["ContentDistribution"] is not JsonObject cd) return differences;
        foreach (var name in cd.Select(p => p.Key).ToList())
        {
            var own = ContentDistributionNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (own is null || own == name) continue;
            var other = cd[name];
            cd.Remove(name);
            if (!cd.ContainsKey(own))
            {
                cd[own] = other;
                continue;
            }
            var kept = cd[own];
            if (SiteDataMigration.Canonical(kept) != SiteDataMigration.Canonical(other))
                differences.Add(new Difference(own, Show(kept), Show(other)));
        }
        return differences;
    }

    private static string Show(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node?.ToJsonString() ?? "";

    /// <summary>
    /// Writes the values of the PowerShell app that were left to the list of the site and adds one message that names the list. The same
    /// difference is written and reported once. Never throws for a file that cannot be written.
    /// </summary>
    public static void Report(string siteFolder, string siteFolderName, IReadOnlyList<Difference> differences)
    {
        if (differences.Count == 0) return;
        var list = Path.Combine(siteFolder, SiteStartup.KeptListFileName);
        var identity = new StringBuilder(siteFolderName);
        var block = new StringBuilder();
        foreach (var d in differences)
        {
            block.Append("\r\nThe PowerShell app and App Packager Desktop hold two values for ").Append(d.Name == "DpGroupName" ? "the distribution point group, " : "").Append("ContentDistribution.").Append(d.Name)
                .Append(" of ConfigMgr site ").Append(siteFolderName).Append(". Desktop uses its own value. Nothing was deleted from the PowerShell app.\r\n")
                .Append("In use now:       ").Append(d.Kept).Append("\r\n")
                .Append("PowerShell value: ").Append(d.Other).Append("\r\n");
            identity.Append('|').Append(d.Name).Append('|').Append(d.Kept).Append('|').Append(d.Other);
        }
        try
        {
            var current = File.Exists(list) ? File.ReadAllText(list) : "";
            if (!current.Contains(block.ToString(), StringComparison.Ordinal))
            {
                var head = current.Length == 0 ? $"Data that was not copied into ConfigMgr site {siteFolderName}. Nothing was deleted.\r\n" : "";
                File.AppendAllText(list, head + block, new UTF8Encoding(false));
            }
            var id = "spelling:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString())));
            SiteDataNotices.Add(SiteDataPaths.DataRoot, id,
                $"The PowerShell app and App Packager Desktop hold two values for the distribution point group of ConfigMgr site {siteFolderName}. Desktop uses its own value. The list is in {list}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
