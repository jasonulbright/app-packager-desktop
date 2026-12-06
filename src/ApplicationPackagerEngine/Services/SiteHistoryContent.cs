using System.Data.SQLite;
using System.Globalization;

namespace ApplicationPackagerEngine.Services;

/// <summary>What a history.db holds, for the decision whether another database may take its place.</summary>
internal enum HistoryContent
{
    Unreadable,
    /// <summary>No row beyond the schema ledger.</summary>
    Empty,
    /// <summary>Only rows that a start or a version check writes again.</summary>
    Observations,
    /// <summary>Rows of work that the user did: stage, package, publish, site operations.</summary>
    Work,
}

internal static class SiteHistoryContent
{
    private static readonly (string Table, string Where)[] WorkRows =
    [
        ("package_inventory", ""),
        ("SiteOperations", ""),
        ("history", ""),
        ("destination_inventory", "WHERE last_attempt_outcome <> 'LegacyImported'"),
        ("inventory_operations", "WHERE kind NOT LIKE 'Check%'"),
        ("inventory_events", "WHERE outcome <> 'LegacyImported' AND IFNULL(source, '') <> 'legacy-settings' AND kind NOT IN ('VendorCheck', 'EnvironmentObservation', 'VulnerabilityCheck')"),
    ];

    /// <summary>Tables whose rows move from a replaced database into its replacement when the replacement lacks them.</summary>
    private static readonly string[] CarriedTables =
        ["vendor_inventory", "environment_inventory", "destination_inventory", "inventory_identities", "inventory_operations", "inventory_events", "vulnerability_inventory"];

    private static SQLiteConnection Open(string path, bool readOnly)
    {
        var builder = new SQLiteConnectionStringBuilder { DataSource = path, Version = 3, Pooling = false, ReadOnly = readOnly, FailIfMissing = true };
        var connection = new SQLiteConnection(builder.ConnectionString);
        connection.Open();
        return connection;
    }

    private static List<string> Tables(SQLiteConnection connection, string schema = "main")
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM {schema}.sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    private static long Count(SQLiteConnection connection, string table, string where)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\" {where}";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public static HistoryContent Inspect(string path)
    {
        try
        {
            using var connection = Open(path, readOnly: true);
            var tables = Tables(connection);
            foreach (var (table, where) in WorkRows)
                if (tables.Contains(table, StringComparer.OrdinalIgnoreCase) && Count(connection, table, where) > 0)
                    return HistoryContent.Work;
            return tables.Any(t => !t.Equals("inventory_migrations", StringComparison.OrdinalIgnoreCase) && Count(connection, t, "") > 0)
                ? HistoryContent.Observations
                : HistoryContent.Empty;
        }
        catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return HistoryContent.Unreadable;
        }
    }

    /// <summary>
    /// Adds to <paramref name="target"/> each row of <paramref name="replaced"/> that it lacks. A row that the target holds stays as it is.
    /// A table or column that one side lacks is skipped.
    /// </summary>
    public static void CarryOver(string replaced, string target)
    {
        using var connection = Open(target, readOnly: false);
        using (var attach = connection.CreateCommand())
        {
            attach.CommandText = "ATTACH DATABASE $path AS replaced";
            attach.Parameters.AddWithValue("$path", replaced);
            attach.ExecuteNonQuery();
        }
        var have = Tables(connection);
        var other = Tables(connection, "replaced");
        using var transaction = connection.BeginTransaction();
        foreach (var table in CarriedTables)
        {
            if (!have.Contains(table, StringComparer.OrdinalIgnoreCase) || !other.Contains(table, StringComparer.OrdinalIgnoreCase)) continue;
            var shared = Columns(connection, "main", table).Intersect(Columns(connection, "replaced", table), StringComparer.OrdinalIgnoreCase).ToList();
            // The row number of the event log is not the identity of an event; event_id is.
            if (table == "inventory_events") shared.RemoveAll(c => c.Equals("id", StringComparison.OrdinalIgnoreCase));
            if (shared.Count == 0) continue;
            var columns = string.Join(", ", shared.Select(c => $"\"{c}\""));
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = $"INSERT OR IGNORE INTO main.\"{table}\" ({columns}) SELECT {columns} FROM replaced.\"{table}\"";
            insert.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    /// <summary>
    /// True when <paramref name="whole"/> holds every row of <paramref name="part"/>, as a restore of the earlier history leaves it.
    /// Reads both files and changes neither. False when a file cannot be read.
    /// </summary>
    public static bool Includes(string whole, string part)
    {
        try
        {
            using var connection = Open(whole, readOnly: true);
            using (var attach = connection.CreateCommand())
            {
                attach.CommandText = "ATTACH DATABASE $path AS part";
                attach.Parameters.AddWithValue("$path", part);
                attach.ExecuteNonQuery();
            }
            var have = Tables(connection);
            foreach (var table in Tables(connection, "part"))
            {
                if (table.Equals("inventory_migrations", StringComparison.OrdinalIgnoreCase)) continue;
                if (!have.Contains(table, StringComparer.OrdinalIgnoreCase))
                {
                    // A table that the whole lacks is fine when the part holds no row in it; the other tables still need their comparison.
                    if (RowCount(connection, "part", table) == 0) continue;
                    return false;
                }
                var shared = Columns(connection, "main", table).Intersect(Columns(connection, "part", table), StringComparer.OrdinalIgnoreCase).ToList();
                if (table == "inventory_events") shared.RemoveAll(c => c.Equals("id", StringComparison.OrdinalIgnoreCase));
                if (shared.Count == 0) continue;
                var same = string.Join(" AND ", shared.Select(c => $"m.\"{c}\" IS p.\"{c}\""));
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT COUNT(*) FROM part.\"{table}\" AS p WHERE NOT EXISTS (SELECT 1 FROM main.\"{table}\" AS m WHERE {same})";
                if (Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static long RowCount(SQLiteConnection connection, string schema, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {schema}.\"{table}\"";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<string> Columns(SQLiteConnection connection, string schema, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA {schema}.table_info(\"{table}\")";
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) result.Add(reader.GetString(1));
        return result;
    }

    /// <summary>
    /// The ConfigMgr environments that a history.db names, as site code and provider. Empty when it names none or cannot be read.
    /// </summary>
    public static IReadOnlyList<(string SiteCode, string Provider)> ConfigMgrSites(string path)
    {
        var result = new List<(string, string)>();
        if (!File.Exists(path)) return result;
        try
        {
            using var connection = Open(path, readOnly: true);
            var tables = Tables(connection);
            foreach (var table in new[] { "environment_inventory", "destination_inventory", "inventory_events" })
            {
                if (!tables.Contains(table, StringComparer.OrdinalIgnoreCase)) continue;
                var columns = Columns(connection, "main", table);
                if (!columns.Contains("destination", StringComparer.OrdinalIgnoreCase) || !columns.Contains("environment_key", StringComparer.OrdinalIgnoreCase)) continue;
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT DISTINCT environment_key FROM \"{table}\" WHERE destination = 'ConfigMgr' AND environment_key IS NOT NULL";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var parts = reader.GetString(0).Split('|');
                    if (parts.Length == 2 && SiteDataPaths.IsValidSiteCode(parts[0]))
                        result.Add((parts[0].ToUpperInvariant(), parts[1]));
                }
            }
        }
        catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidCastException)
        {
            return [];
        }
        return result.Distinct().ToList();
    }
}
