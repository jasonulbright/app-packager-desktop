using System.Globalization;
using System.Text;

namespace ApplicationPackagerEngine.Services.Wsus;

/// <summary>
/// The rules of the update life that do not need a server: which rows Expire Superseded takes, when a published update needs a
/// revision, how an approval deadline reads, and the CSV export of the list.
/// </summary>
public static class WsusLifecycle
{
    /// <summary>The rows that are superseded and not yet expired: the older versions that stay on the server after a newer version replaced them.</summary>
    public static IReadOnlyList<WsusPublishedUpdate> SupersededToExpire(IEnumerable<WsusPublishedUpdate> rows) =>
        rows.Where(r => r.Superseded && !r.Expired).ToList();

    /// <summary>
    /// True when the update on the server has another title or description than the stage would publish. The two are the only
    /// things a revision changes: the install command, the rules, the return codes and the files stay as published.
    /// </summary>
    public static bool NeedsRevision(WsusUpdateCandidate existing, string title, string description) =>
        !string.Equals(existing.Title, title, StringComparison.Ordinal)
        || !string.Equals(NormalizeLines(existing.Description), NormalizeLines(description), StringComparison.Ordinal);

    // The build id is not part of the comparison: staging the same version from a new build must not revise the update.
    private static string NormalizeLines(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.Replace("\r\n", "\n").TrimEnd(), @" from build [^\n]*?\.(?=\n|$)", ".", System.Text.RegularExpressions.RegexOptions.Multiline);

    private static readonly string[] KeptMarkers = ["AppPackager identity:", "AppPackager plan:"];

    /// <summary>
    /// The description after a revision: the new text, then the identity line and the plan digest line of the update. Those two lines
    /// drive supersedence and the repeat-publish check, so a revision never drops or edits them. A line of the new text that starts
    /// like one of them is left out.
    /// </summary>
    public static string ReviseDescription(string current, string text)
    {
        var kept = current.Replace("\r\n", "\n").Split('\n')
            .Where(l => KeptMarkers.Any(m => l.StartsWith(m, StringComparison.Ordinal))).Select(l => l.TrimEnd()).ToList();
        var free = text.Replace("\r\n", "\n").Split('\n')
            .Where(l => !KeptMarkers.Any(m => l.TrimStart().StartsWith(m, StringComparison.Ordinal))).Select(l => l.TrimEnd()).ToList();
        while (free.Count > 0 && string.IsNullOrWhiteSpace(free[^1])) free.RemoveAt(free.Count - 1);
        return string.Join("\r\n", free.Concat([""]).Concat(kept));
    }

    /// <summary>
    /// An approval deadline typed as UTC: a date and time such as 2026-12-31 18:00, or a full ISO 8601 time. A text without a
    /// zone is read as UTC. Empty text means no deadline.
    /// </summary>
    public static bool TryParseDeadline(string? text, out DateTimeOffset? deadline, out string error)
    {
        deadline = null;
        error = "";
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            deadline = parsed;
            return true;
        }
        error = $"The deadline '{text.Trim()}' is not a date and time. Use UTC, for example 2026-12-31 18:00.";
        return false;
    }

    public static readonly IReadOnlyList<string> CsvColumns =
        ["Title", "Type", "Version", "Revision", "Created", "Approved For", "Declined", "Superseded", "Expired", "Package ID", "Identity"];

    /// <summary>The list as CSV (header line, then one line per update, CRLF line ends). A cell that starts with = + - or @ gets a leading apostrophe, so a spreadsheet does not run it as a formula.</summary>
    public static string ToCsv(IEnumerable<WsusPublishedUpdate> rows)
    {
        var text = new StringBuilder();
        text.Append(string.Join(",", CsvColumns.Select(Cell))).Append("\r\n");
        foreach (var row in rows)
        {
            string[] cells =
            [
                row.Title, row.PackageType, row.Version, row.Revision.ToString(CultureInfo.InvariantCulture), row.CreatedText, row.ApprovedFor,
                row.Declined.ToString(), row.Superseded.ToString(), row.Expired.ToString(), row.PackageId, row.IdentityTag
            ];
            text.Append(string.Join(",", cells.Select(Cell))).Append("\r\n");
        }
        return text.ToString();
    }

    private static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}
