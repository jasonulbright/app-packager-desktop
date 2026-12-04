using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Services.Logging;

namespace ApplicationPackagerEngine.Services;

public sealed partial class SiteHygieneService
{
    /// <summary>
    /// One script run: the direct relations, the dependency flags, the applications (latest and older revisions),
    /// the deployment types and the security scope of the account. No application definition is read.
    /// </summary>
    public async Task<RelationInventory> LoadRelationsAsync(CancellationToken ct)
    {
        var parameters = new ConfigMgrParameters { { "Operation", "Read" }, { "Sets", HygieneChecks.RelationReadSets }, { "MaxRows", MaxRows } };
        HygieneSiteRead read;
        try
        {
            read = await RunAsync(parameters, Connection(), ct, ReadTimeout).ConfigureAwait(false);
        }
        catch (OtherConnectionException)
        {
            throw new HygieneServiceException("The relationships were not read: the settings changed to another site or SMS Provider during the read. Try again.");
        }
        var bad = HygieneChecks.RelationSets.Where(s => !read.IsRead(s)).ToList();
        var failed = bad.Where(s => !read.Tables.TryGetValue(s, out var t) || t.State != HygieneSetStates.Cut).ToList();
        if (failed.Count > 0)
        {
            _log?.Warning(LogArea, $"The relationship read failed for {failed.Count} sets: {string.Join(", ", failed.Select(s => s + " (" + (read.Tables.TryGetValue(s, out var t) ? (t.Failure.Length > 0 ? t.Failure : "no status") : "not returned") + ")"))}. The detail of each failed set is in the lines above.");
            throw new HygieneServiceException("The application relationships could not be read from ConfigMgr: the read of " + string.Join(", ", failed.Select(Label)) + " failed. Try again; the log has the details.");
        }
        var inventory = HygieneChecks.Inventory(read);
        if (bad.Count > 0)
        {
            var note = "The list is cut: " + string.Join(", ", bad.Select(s => $"{Label(s)} ({N(read.Tables[s].Rows.Count)} of {N(read.Tables[s].Total)})")) + " were read in part, so edges and health can be missing or wrong.";
            inventory = inventory with { Truncated = true, Note = note };
        }
        if (!read.IsRead(HygieneSets.AccountScope))
        {
            var unread = "The security scopes of the account were not read, so a missing application shows as Not Visible.";
            inventory = inventory with { Note = string.IsNullOrEmpty(inventory.Note) ? unread : inventory.Note + " " + unread };
        }
        _log?.Info(LogArea, $"Relationships: {N(inventory.Edges.Count)} edges, {N(read.Queries)} queries.");
        return inventory;
    }
}

/// <summary>
/// The chains of one relationship kind as a tree, built on demand: the roots are the sources no edge of the
/// kind points to, then each source that no tree lists yet (a loop, or a part of the graph that only a loop reaches), and
/// the children of a node are its edges. A caller that expands a node already on its path shows it as a loop and stops; that keeps
/// every expansion linear in the edges it shows.
/// </summary>
public static class HygieneRelationTree
{
    public static IReadOnlyList<string> Roots(RelationInventory inventory, string kind)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var edges = inventory.Edges.Where(e => e.Kind == kind).ToList();
        var targets = edges.Where(e => e.ToExists).Select(e => e.ToKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sources = edges.Select(e => e.FromKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string NameOf(string key) => inventory.Apps.TryGetValue(key, out var a) ? a.Name : key;
        var ordered = sources.OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).ThenBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        var children = ChildLookup(inventory, kind);
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(string start)
        {
            var stack = new Stack<string>();
            if (listed.Add(start)) stack.Push(start);
            while (stack.Count > 0)
                foreach (var edge in children[stack.Pop()])
                    if (edge.ToExists && listed.Add(edge.ToKey)) stack.Push(edge.ToKey);
        }
        var roots = ordered.Where(s => !targets.Contains(s)).ToList();
        foreach (var root in roots) Walk(root);
        // A source in a loop is the target of another edge, so no root above lists it, and a loop that no root leads to would be left out:
        // every source that no tree lists yet starts one more tree, in name order, until all of them are listed.
        foreach (var source in ordered)
        {
            if (listed.Contains(source)) continue;
            roots.Add(source);
            Walk(source);
        }
        return roots;
    }

    public static IReadOnlyList<RelationEdge> Children(RelationInventory inventory, string kind, string key)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        return inventory.Edges.Where(e => e.Kind == kind && string.Equals(e.FromKey, key, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>The children of every node of one kind, for a caller that expands many nodes.</summary>
    public static ILookup<string, RelationEdge> ChildLookup(RelationInventory inventory, string kind)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        return inventory.Edges.Where(e => e.Kind == kind).ToLookup(e => e.FromKey, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The glyph and text of a node: a check for healthy, a warning for disabled or content-less, a cross for missing or retired.</summary>
    public static (string Glyph, string Text) Health(RelationInventory inventory, string key, bool exists)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (!exists || !inventory.Apps.TryGetValue(key, out var app)) return ("✗", "Missing");
        if (app.IsExpired) return ("✗", "Retired");
        if (!app.IsEnabled) return ("⚠", "Disabled");
        if (!app.HasContent) return ("⚠", "No content");
        return ("✓", RelationHealth.Healthy);
    }
}
