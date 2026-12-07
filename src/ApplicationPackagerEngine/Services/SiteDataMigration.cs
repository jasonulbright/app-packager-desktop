using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Services;

/// <summary>Where a migrated item ends. One row of the report.</summary>
public static class SiteMigrationStatus
{
    /// <summary>Dry run: the item would be copied.</summary>
    public const string Planned = "Planned";
    /// <summary>The item was copied and its SHA-256 matched.</summary>
    public const string Copied = "Copied";
    /// <summary>The destination exists with the same content. Nothing changed.</summary>
    public const string AlreadyDone = "AlreadyDone";
    /// <summary>The destination exists with different content. Both stay. Nothing was written.</summary>
    public const string Conflict = "Conflict";
    /// <summary>The destination holds what an earlier run wrote, and the source changed since. Nothing was written.</summary>
    public const string SourceChanged = "SourceChanged";
    /// <summary>The source is not on this machine. Nothing to do.</summary>
    public const string NotPresent = "NotPresent";
    /// <summary>A global item. It stays where it is.</summary>
    public const string GlobalStays = "GlobalStays";
    /// <summary>A secret. It is never copied.</summary>
    public const string SecretNotCopied = "SecretNotCopied";
    /// <summary>The item cannot be copied now (database in use, link, invalid file). Nothing was written.</summary>
    public const string Blocked = "Blocked";
    /// <summary>The copy did not match its source hash, or an I/O error occurred. The run stopped.</summary>
    public const string Failed = "Failed";
}

public sealed record SiteMigrationItem(
    string Id,
    string Scope,
    string Source,
    string Destination,
    string Sha256,
    string Status,
    string Detail,
    bool Retry = false);

public sealed record SiteMigrationReport(
    bool DryRun,
    string? SiteCode,
    string? SiteFolder,
    string Outcome,
    string Reason,
    IReadOnlyList<SiteMigrationItem> Items)
{
    /// <summary>The copy of the site files that was made before a value or file of the site was replaced; null when none was needed.</summary>
    public string? BackupFolder { get; init; }

    public int Count(string status) => Items.Count(i => i.Status == status);

    /// <summary>True for a run (not a dry run) that wrote no file.</summary>
    public bool ChangedNothing => !DryRun && Count(SiteMigrationStatus.Copied) == 0;

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Site data migration ({(DryRun ? "dry run" : "run")}): {Outcome}");
        if (SiteCode is not null) sb.AppendLine($"Site: {SiteCode}  Folder: {SiteFolder}");
        if (Reason.Length > 0) sb.AppendLine(Reason);
        foreach (var i in Items)
            sb.AppendLine($"{i.Status,-15} {i.Scope,-6} {i.Id} | {i.Source} -> {(i.Destination.Length == 0 ? "-" : i.Destination)} | {(i.Sha256.Length == 0 ? "-" : i.Sha256)}{(i.Detail.Length == 0 ? "" : " | " + i.Detail)}");
        return sb.ToString();
    }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
}

/// <summary>Inputs of a migration. The defaults are the live per-user locations.</summary>
public sealed class SiteMigrationOptions
{
    /// <summary>AppDataPaths.Root: settings.json, Deployments, SiteHygiene, DpContent and the others.</summary>
    public string Root { get; init; } = AppDataPaths.Root;
    /// <summary>AppDataPaths.LegacyRoot: history.db and the Check ConfigMgr result.</summary>
    public string LegacyRoot { get; init; } = AppDataPaths.LegacyRoot;
    /// <summary>The data root of the site layout (SiteDataPaths.DataRoot).</summary>
    public string DataRoot { get; init; } = SiteDataPaths.DataRoot;
    /// <summary>Test hook. Called with a stage ("temp-written", "item-done") and the destination path. A throw simulates a crash.</summary>
    public Action<string, string>? Hook { get; init; }
    /// <summary>The site that receives the data; null takes the site code of settings.json.</summary>
    public string? TargetSite { get; init; }
    /// <summary>The provider of the data when settings.json holds none, or when the target is not the site of settings.json.</summary>
    public string? Provider { get; init; }
    /// <summary>The folder of the site that receives the data (AB1 or AB1~2); null takes the folder named by the site code.</summary>
    public string? TargetFolder { get; init; }
    /// <summary>A dry run goes on after an item that cannot be read, so the report names every item. A run always stops there.</summary>
    public bool KeepGoing { get; init; }
    /// <summary>Time source for site.json and the marker.</summary>
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;
}

/// <summary>
/// Migration of the single-site data of APD into the per-site layout. Copies, never moves: every old file stays and
/// keeps its content. A copy is accepted only when its SHA-256 equals the source. Secrets are never copied.
/// A record of this class in migration.json shows what it placed, so a later run does not bring back what the user removed.
/// Until <see cref="StampFileName"/> exists in the site folder, a value or file of the site that is only a default gives way to
/// the single-site data. The site files are copied to a backup folder before one of them is replaced.
/// </summary>
public static class SiteDataMigration
{
    public const string MarkerFileName = "migration.json";
    /// <summary>Written by APD when its migration of a site is finished. Other apps write migration.json too, so that file alone does not show it.</summary>
    public const string StampFileName = "apd-migrated.json";
    public const string BackupFolderPrefix = "backup-before-data-repair-";
    public const string EarlierSettingsFileName = "earlier-settings.json";
    public const string EarlierAppStateFileName = "earlier-app-state.json";
    /// <summary>Starts the part of a report row that names the off flags that the earlier data turned on.</summary>
    internal const string ReplacedOffMarker = "replaced values that were off: ";
    private const string HistoryId = "history-db";
    private const string AppStateId = "app-state";
    public const string LegacyMarker = "legacy-single-site";

    /// <summary>Scope manifest ids that the migration copies, by group. Tests check them against scope-manifest.json.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> SiteGroups = new Dictionary<string, string[]>
    {
        ["settings"] = ["apd.site-code", "apd.provider", "apd.discovery-source", "apd.sql-server", "apd.sql-database", "apd.sql-sign-in", "apd.share-root", "apd.content-distribution",
            "apd.distribution-overrides", "apd.destinations", "apd.wsus", "apd.hygiene-options", "apd.monitor-config"],
        ["app-state"] = ["apd.app-state-current", "apd.app-state-published"],
        ["check-cm-result"] = ["apd.check-cm-result"],
        ["history-db"] = ["apd.inventory", "apd.site-operations"],
        ["deployments"] = ["apd.deployments"],
        ["hygiene"] = ["apd.hygiene-stores"],
        ["dpcontent"] = ["apd.dpcontent"],
        ["pivots"] = ["apd.pivots"],
        ["maintenance"] = ["apd.maintenance"],
        ["collections"] = ["apd.collections"],
    };

    /// <summary>Global manifest ids. They stay where they are.</summary>
    public static readonly IReadOnlyList<string> GlobalIds =
    [
        "apd.intune-tenant", "apd.intune-client", "apd.app-state-latest", "apd.one-click", "apd.app-settings", "apd.packaging-options",
        "apd.ui", "apd.deployment-templates", "apd.cve-cache", "apd.templates", "apd.logs",
    ];

    /// <summary>Secret manifest ids. They are never copied.</summary>
    public static readonly IReadOnlyList<string> SecretIds = ["apd.github-token", "apd.intune-secret", "apd.feed-credentials", "apd.nvd-key", "apd.sql-password"];

    internal static readonly Regex SecretName = new("token|secret|password|passwd|pwd|apikey|api_key|api-key|privatekey|private_key|private-key|accesskey|access_key|access-key|authorization|connectionstring|connection_string|connection-string|credential|protected|webhook", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The report of what a run would do. Writes nothing and creates no folder.</summary>
    public static SiteMigrationReport Plan(SiteMigrationOptions? options = null) => Execute(options ?? new SiteMigrationOptions(), dryRun: true);

    /// <summary>Copies the site items, verifies each by SHA-256 and writes the marker. Safe to run again and after a crash.</summary>
    public static SiteMigrationReport Run(SiteMigrationOptions? options = null) => Execute(options ?? new SiteMigrationOptions(), dryRun: false);

    /// <summary>One thing to copy. Content is set for a generated file. Owned is set for a shared JSON settings file: the top-level keys this migration owns.</summary>
    private sealed record Candidate(string Id, string Source, string Destination, byte[]? Content, JsonObject? Owned = null);

    private sealed class Context(SiteMigrationOptions options, bool dryRun, Marker marker, string siteFolder, bool replaceDefaults)
    {
        public SiteMigrationOptions Options { get; } = options;
        public bool DryRun { get; } = dryRun;
        public Marker Marker { get; } = marker;
        public string SiteFolder { get; } = siteFolder;
        public bool ReplaceDefaults { get; } = replaceDefaults;
        public List<SiteMigrationItem> Items { get; } = [];
        public JsonObject? EarlierSettings { get; set; }
        public JsonObject? EarlierAppState { get; set; }
        public string? BackupFolder { get; private set; }

        /// <summary>Copies every file of the site, and the single-site values of the two JSON files, once per run.</summary>
        public void Backup()
        {
            if (DryRun || BackupFolder is not null) return;
            // A folder that a stopped run left half written is not a backup: the copy goes to a .partial folder that is renamed at the end.
            foreach (var stale in Directory.EnumerateDirectories(SiteFolder, BackupFolderPrefix + "*.partial"))
                Directory.Delete(stale, recursive: true);
            var name = BackupFolderPrefix + Options.UtcNow().ToUniversalTime().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            var target = Path.Combine(SiteFolder, name);
            for (var n = 2; Directory.Exists(target); n++) target = Path.Combine(SiteFolder, name + "-" + n);
            var partial = target + ".partial";
            var files = Directory.EnumerateFiles(SiteFolder, "*", SearchOption.AllDirectories).ToList();
            try
            {
                Directory.CreateDirectory(partial);
                foreach (var file in files)
                {
                    var relative = Path.GetRelativePath(SiteFolder, file);
                    if (relative.StartsWith(BackupFolderPrefix, StringComparison.OrdinalIgnoreCase)
                        || relative.EndsWith(".migrating", StringComparison.OrdinalIgnoreCase) || relative.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                        || IsUnderReparsePoint(SiteFolder, file)) continue;
                    var copy = Path.Combine(partial, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var output = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        input.CopyTo(output);
                    Options.Hook?.Invoke("backup-file", copy);
                }
                if (EarlierSettings is not null) File.WriteAllText(Path.Combine(partial, EarlierSettingsFileName), ToStable(EarlierSettings), new UTF8Encoding(false));
                if (EarlierAppState is not null) File.WriteAllText(Path.Combine(partial, EarlierAppStateFileName), ToStable(EarlierAppState), new UTF8Encoding(false));
                Directory.Move(partial, target);
            }
            catch
            {
                try { Directory.Delete(partial, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
            BackupFolder = target;
        }
    }

    private static SiteMigrationReport Execute(SiteMigrationOptions o, bool dryRun)
    {
        var settingsPath = Path.Combine(o.Root, "settings.json");
        JsonObject? settings = null;
        if (!File.Exists(settingsPath))
            return Refuse(dryRun, "NothingMigrated", $"No site code is configured: {settingsPath} does not exist.");
        try
        {
            settings = JsonNode.Parse(File.ReadAllText(settingsPath), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        if (settings is null)
            return Refuse(dryRun, "NothingMigrated", "No site code is configured: settings.json is not a valid JSON object.");
        var saved = settings["SiteCodeSaved"] is JsonValue sv && sv.TryGetValue<bool>(out var b) && b;
        var code = settings["SiteCode"] is JsonValue cv && cv.TryGetValue<string>(out var s) ? s : null;
        if (!saved)
            return Refuse(dryRun, "NothingMigrated", "No site code is configured: the site code was never saved in settings.json. Nothing is migrated until the user chooses a code.");
        if (!SiteDataPaths.IsValidSiteCode(code))
            return Refuse(dryRun, "NothingMigrated", $"No site code is configured: '{code}' is not a valid site code.");

        var siteCode = (o.TargetSite ?? code!).ToUpperInvariant();
        var otherSite = siteCode != code!.ToUpperInvariant();
        if (o.TargetFolder is not null && !(SiteDataPaths.TryParseFolderName(o.TargetFolder, out var folderName) && folderName is not null && folderName.SiteCode == siteCode))
            return Refuse(dryRun, "NothingMigrated", $"The folder '{o.TargetFolder}' does not belong to site {siteCode}.");
        var siteFolder = SiteDataPaths.GetSiteFolder(o.TargetFolder ?? siteCode, dataRoot: o.DataRoot);
        var replaceDefaults = !File.Exists(Path.Combine(siteFolder, StampFileName));
        var items = new List<SiteMigrationItem>();
        Marker startMarker;
        try { startMarker = ReadOrQuarantineMarker(o, siteFolder, dryRun, items); }
        catch (IOException ex)
        {
            return new SiteMigrationReport(dryRun, siteCode, siteFolder, "Failed", "",
                [new SiteMigrationItem("migration.json", "site", Path.Combine(siteFolder, MarkerFileName), "", "", SiteMigrationStatus.Failed, ex.Message)]);
        }
        var context = new Context(o, dryRun, startMarker, siteFolder, replaceDefaults);
        context.Items.AddRange(items);
        items = context.Items;

        // The provider in settings.json belongs to the site of settings.json.
        var provider = !otherSite && settings["ProviderMachine"] is JsonValue pv && pv.TryGetValue<string>(out var ps) ? ps : "";
        if (string.IsNullOrWhiteSpace(provider)) provider = o.Provider ?? "";

        // 1. site.json: identity. Written once. An existing valid file stays as it is.
        var siteJson = Path.Combine(siteFolder, "site.json");
        try { items.Add(HandleSiteJson(o, dryRun, siteCode, siteFolder, siteJson, provider)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SiteMigrationVerifyException)
        {
            items.Add(new SiteMigrationItem("site.json", "site", "(identity)", siteJson, "", SiteMigrationStatus.Failed, ex.Message));
            return new SiteMigrationReport(dryRun, siteCode, siteFolder, "Failed", "", items);
        }

        // 2. Composite items built from settings.json and monitor-config.json (never a secret).
        var candidates = new List<Candidate>();
        var settingsExtract = ExtractSiteSettings(settings, Path.Combine(o.Root, "monitor-config.json"), out var dropped);
        if (otherSite)
        {
            settingsExtract["SiteCode"] = siteCode;
            settingsExtract.Remove("ProviderMachine");
            if (settingsExtract["CveMonitorSiteCode"] is JsonValue monitored && !string.Equals(monitored.ToString(), siteCode, StringComparison.OrdinalIgnoreCase))
                settingsExtract.Remove("CveMonitorSiteCode");
        }
        if (provider.Length > 0 && string.IsNullOrWhiteSpace(settingsExtract["ProviderMachine"]?.ToString())) settingsExtract["ProviderMachine"] = provider;
        context.EarlierSettings = settingsExtract;
        context.EarlierAppState = ExtractAppState(settings);
        candidates.Add(new Candidate("settings", settingsPath, Path.Combine(siteFolder, "settings.json"), Encoding.UTF8.GetBytes(ToStable(settingsExtract)), settingsExtract));
        if (context.EarlierAppState is { } appState)
            candidates.Add(new Candidate("app-state", settingsPath, Path.Combine(siteFolder, "state", "app-state.json"), Encoding.UTF8.GetBytes(ToStable(appState)), appState));

        // 3. Plain files and folders.
        AddFile(candidates, "check-cm-result", Path.Combine(o.LegacyRoot, "CheckConfigMgrResult.csv"), Path.Combine(siteFolder, "results", "CheckConfigMgrResult.csv"));
        AddFile(candidates, "check-cm-result", Path.Combine(o.LegacyRoot, "CheckConfigMgrResult.json"), Path.Combine(siteFolder, "results", "CheckConfigMgrResult.json"));
        AddFile(candidates, HistoryId, Path.Combine(o.LegacyRoot, SiteHistoryDatabase.FileName), Path.Combine(siteFolder, "results", SiteHistoryDatabase.FileName));
        AddFolder(candidates, "deployments", Path.Combine(o.Root, "Deployments", "Rings"), Path.Combine(siteFolder, "deployments", "rings"), items);
        AddFile(candidates, "deployments", Path.Combine(o.Root, "Deployments", "deployment-audit.jsonl"), Path.Combine(siteFolder, "deployments", "audit.jsonl"));
        AddFolder(candidates, "hygiene", Path.Combine(o.Root, "SiteHygiene"), Path.Combine(siteFolder, "hygiene"), items);
        AddFolder(candidates, "dpcontent", Path.Combine(o.Root, "DpContent"), Path.Combine(siteFolder, "dpcontent"), items);
        AddFolder(candidates, "pivots", Path.Combine(o.Root, "PivotsScripts", "Sessions"), Path.Combine(siteFolder, "pivots", "sessions"), items, siteCode);
        AddFolder(candidates, "maintenance", Path.Combine(o.Root, "MaintenanceWindows", "Reports"), Path.Combine(siteFolder, "maintenance", "reports"), items);
        AddFolder(candidates, "collections", Path.Combine(o.Root, "Collections", "Reports"), Path.Combine(siteFolder, "collections", "reports"), items);

        // 4. Process. A failure stops the run: the old files stay in use and nothing later is copied.
        var failed = false;
        var done = new List<MarkerEntry>();
        foreach (var c in candidates)
        {
            if (failed && !(dryRun && o.KeepGoing)) break;
            var first = items.Count;
            var entry = ProcessCandidate(context, c);
            var added = items.Skip(first).ToList();
            var itemFailed = added.Any(i => i.Status == SiteMigrationStatus.Failed);
            failed |= itemFailed;
            var copied = added.Any(i => i.Status == SiteMigrationStatus.Copied);
            if (!dryRun && !itemFailed && entry is not null)
            {
                done.Add(entry);
                if (copied && !TryWriteMarker(o, siteFolder, done, false, items)) { failed = true; break; }
            }
            if (!dryRun && copied) o.Hook?.Invoke("item-done", c.Destination);
        }

        // 5. Global and secret entries: reported, never touched.
        foreach (var id in GlobalIds) items.Add(new SiteMigrationItem(id, "global", "(stays where it is)", "", "", SiteMigrationStatus.GlobalStays, "not copied"));
        foreach (var id in SecretIds) items.Add(new SiteMigrationItem(id, "secret", "(never copied)", "", "", SiteMigrationStatus.SecretNotCopied, "secrets are never copied into a site folder"));
        if (dropped.Count > 0)
            items.Add(new SiteMigrationItem("settings", "secret", "settings.json", "", "", SiteMigrationStatus.SecretNotCopied, "dropped from the site copy: " + string.Join(", ", dropped)));

        var changed = items.Any(i => i.Status == SiteMigrationStatus.Copied);
        var open = items.Any(i => i.Status is SiteMigrationStatus.Conflict or SiteMigrationStatus.Blocked);
        string outcome;
        if (failed) outcome = "Failed";
        else if (dryRun) outcome = "DryRun";
        else if (changed) outcome = open ? "MigratedWithConflicts" : "Migrated";
        else outcome = open || items.Any(i => i.Status == SiteMigrationStatus.SourceChanged) ? "NothingChangedWithConflicts" : "NothingChanged";

        if (!dryRun && !failed)
        {
            if ((!open || done.Count > 0) && !TryWriteMarker(o, siteFolder, done, !open, items)) outcome = "Failed";
            // A file in use is tried again at the next start; every other result is final.
            else if (!items.Any(i => i.Retry)) WriteStamp(siteFolder, siteCode, o.UtcNow());
        }

        return new SiteMigrationReport(dryRun, siteCode, siteFolder, outcome, "", items) { BackupFolder = context.BackupFolder };
    }

    /// <summary>Writes the marker. False, with a Failed row, when the marker exists and cannot be read: nothing was written.</summary>
    private static bool TryWriteMarker(SiteMigrationOptions o, string siteFolder, List<MarkerEntry> done, bool complete, List<SiteMigrationItem> items)
    {
        try
        {
            WriteMarker(o, siteFolder, done, complete, items);
            return true;
        }
        catch (IOException ex)
        {
            items.Add(new SiteMigrationItem("migration.json", "site", Path.Combine(siteFolder, MarkerFileName), "", "", SiteMigrationStatus.Failed, ex.Message));
            return false;
        }
    }

    /// <summary>Writes <see cref="StampFileName"/> into a site folder when it is not there.</summary>
    internal static void WriteStamp(string siteFolder, string siteCode, DateTime utcNow)
    {
        var path = Path.Combine(siteFolder, StampFileName);
        if (File.Exists(path)) return;
        Directory.CreateDirectory(siteFolder);
        var node = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["siteCode"] = siteCode,
            ["migratedUtc"] = UtcText(utcNow),
        };
        var temp = path + ".tmp";
        File.WriteAllText(temp, ToStable(node), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    private static string UtcText(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>True when the marker holds a record of another writer for this destination: it replaced the record of this class when it wrote the file.</summary>
    internal static bool HasOtherWritersRecord(string siteFolder, string destination) =>
        ReadMarker(Path.Combine(siteFolder, MarkerFileName)).Items.Any(m => !IsOwn(m) && SamePath(m.Destination, destination));

    /// <summary>True when the marker of a site folder holds a record that this class wrote.</summary>
    internal static bool HasOwnRecord(string siteFolder) => ReadMarker(Path.Combine(siteFolder, MarkerFileName)).Items.Any(IsOwn);

    private static SiteMigrationReport Refuse(bool dryRun, string outcome, string reason) =>
        new(dryRun, null, null, outcome, reason, []);

    // ---- items ----

    private static void AddFile(List<Candidate> list, string id, string source, string destination)
    {
        if (File.Exists(source)) list.Add(new Candidate(id, source, destination, null));
    }

    private static void AddFolder(List<Candidate> list, string id, string sourceDir, string destDir, List<SiteMigrationItem> report, string? siteCode = null)
    {
        if (!Directory.Exists(sourceDir)) return;
        if (AppDataPaths.IsReparsePointDirectory(sourceDir))
        {
            report.Add(new SiteMigrationItem(id, "site", sourceDir, "", "", SiteMigrationStatus.Blocked, "the folder is a junction or symbolic link"));
            return;
        }
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(sourceDir, file);
            if (IsUnderReparsePoint(sourceDir, file))
            {
                report.Add(new SiteMigrationItem(id, "site", file, "", "", SiteMigrationStatus.Blocked, "the path crosses a junction or symbolic link"));
                continue;
            }
            if (id == "pivots" && SessionSite(file) is { } other && other != siteCode)
            {
                report.Add(new SiteMigrationItem(id, "site", file, "", "", SiteMigrationStatus.Blocked, $"the session names site {other}, not this site; run the migration for that site"));
                continue;
            }
            list.Add(new Candidate(id, file, Path.Combine(destDir, relative), null));
        }
    }

    /// <summary>The site code inside a Pivots session file when it is a valid code, else null.</summary>
    private static string? SessionSite(string file)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject o && o["SiteCode"] is JsonValue v && v.TryGetValue<string>(out var code)
                && SiteDataPaths.IsValidSiteCode(code)) return code.ToUpperInvariant();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static bool IsUnderReparsePoint(string root, string file)
    {
        var dir = Path.GetDirectoryName(file);
        while (!string.IsNullOrEmpty(dir) && dir.Length > root.Length)
        {
            if (AppDataPaths.IsReparsePointDirectory(dir)) return true;
            dir = Path.GetDirectoryName(dir);
        }
        return (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0;
    }

    private static SiteMigrationItem HandleSiteJson(SiteMigrationOptions o, bool dryRun, string siteCode, string siteFolder, string path, string provider)
    {
        const string Id = "site.json";
        if (File.Exists(path))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var ok = doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("siteCode", out var c) && c.ValueKind == JsonValueKind.String
                    && string.Equals(c.GetString(), siteCode, StringComparison.Ordinal);
                return new SiteMigrationItem(Id, "site", "(identity)", path, Hash(path), ok ? SiteMigrationStatus.AlreadyDone : SiteMigrationStatus.Conflict,
                    ok ? "exists" : "site.json exists for another site code; kept");
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return new SiteMigrationItem(Id, "site", "(identity)", path, "", SiteMigrationStatus.Conflict, "site.json exists and is not valid JSON; kept");
            }
        }
        var now = o.UtcNow().ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var node = new JsonObject
        {
            ["schemaVersion"] = SiteDataPaths.SchemaVersion,
            ["siteCode"] = siteCode,
            ["providers"] = provider.Length > 0 ? new JsonArray(provider) : new JsonArray(),
            ["createdUtc"] = now,
            ["lastUsedUtc"] = now,
            ["migratedFrom"] = LegacyMarker,
        };
        var bytes = Encoding.UTF8.GetBytes(ToStable(node));
        if (dryRun) return new SiteMigrationItem(Id, "site", "(identity)", path, HashBytes(bytes), SiteMigrationStatus.Planned, "");
        WriteVerified(path, bytes, o.Hook);
        return new SiteMigrationItem(Id, "site", "(identity)", path, HashBytes(bytes), SiteMigrationStatus.Copied, "");
    }

    private static MarkerEntry? ProcessCandidate(Context context, Candidate c)
    {
        try
        {
            return c.Owned is not null ? ProcessMerge(context, c) : ProcessFile(context, c);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SiteMigrationVerifyException)
        {
            context.Items.Add(new SiteMigrationItem(c.Id, "site", c.Source, c.Destination, "", SiteMigrationStatus.Failed, ex.Message));
            return null;
        }
    }

    /// <summary>Adds a report row. Returns the marker record of a row that the marker lists.</summary>
    private static MarkerEntry? Row(Context context, Candidate c, string status, string sha, string detail, bool retry = false)
    {
        context.Items.Add(new SiteMigrationItem(c.Id, "site", c.Source, c.Destination, sha, status, detail, retry));
        return status is SiteMigrationStatus.Copied or SiteMigrationStatus.AlreadyDone ? new MarkerEntry(c.Id, c.Source, c.Destination, sha, null) : null;
    }

    private static string? BusySidecar(string database)
    {
        foreach (var side in new[] { "-wal", "-journal" })
        {
            var sidecar = database + side;
            if (File.Exists(sidecar) && new FileInfo(sidecar).Length > 0) return Path.GetFileName(sidecar);
        }
        return null;
    }

    private static MarkerEntry? ProcessFile(Context context, Candidate c)
    {
        var history = c.Id == HistoryId;
        if (history && BusySidecar(c.Source) is { } busy)
            return Row(context, c, SiteMigrationStatus.Blocked, "", $"the database is in use ({busy} is not empty); it is copied at a later start", retry: true);
        var srcHash = Hash(c.Source);
        var own = context.Marker.Items.Where(m => IsOwn(m) && SamePath(m.Destination, c.Destination)).ToList();
        if (Directory.Exists(c.Destination))
            return Row(context, c, SiteMigrationStatus.Conflict, srcHash, "the destination is a folder; kept");
        if (!File.Exists(c.Destination))
        {
            if (own.Count > 0) return Row(context, c, SiteMigrationStatus.NotPresent, srcHash, "removed after the earlier copy; not copied again");
            if (context.DryRun) return Row(context, c, SiteMigrationStatus.Planned, srcHash, "");
            CopyVerified(c.Source, c.Destination, srcHash, context.Options.Hook);
            return Row(context, c, SiteMigrationStatus.Copied, srcHash, "");
        }

        var destHash = Hash(c.Destination);
        if (destHash == srcHash) return Row(context, c, SiteMigrationStatus.AlreadyDone, srcHash, "");
        if (own.Any(m => SamePath(m.Source, c.Source)))
            return Row(context, c, SiteMigrationStatus.SourceChanged, srcHash, "the copy and the earlier file differ since the earlier copy; the copy is kept as it is");
        if (own.Count == 0 && context.ReplaceDefaults)
        {
            if (history) return RestoreHistory(context, c, srcHash, destHash);
            if ((new FileInfo(c.Destination).Length == 0 && new FileInfo(c.Source).Length > 0)
                || (c.Id == "deployments" && SiteMergeRules.IsUnchangedSeedPlan(c.Destination)))
            {
                if (context.DryRun) return Row(context, c, SiteMigrationStatus.Planned, srcHash, "replaces a default file");
                context.Backup();
                CopyVerified(c.Source, c.Destination, srcHash, context.Options.Hook, overwrite: true);
                return Row(context, c, SiteMigrationStatus.Copied, srcHash, "replaced a default file");
            }
        }
        return Row(context, c, SiteMigrationStatus.Conflict, srcHash, $"the destination exists with different content (SHA-256 {destHash}); both are kept");
    }

    /// <summary>The earlier history.db takes the place of a database that holds no work of the user. Rows that only the newer one holds move into it.</summary>
    private static MarkerEntry? RestoreHistory(Context context, Candidate c, string srcHash, string destHash)
    {
        if (BusySidecar(c.Destination) is { } busy)
            return Row(context, c, SiteMigrationStatus.Blocked, srcHash, $"the database of the site is in use ({busy} is not empty); it is copied at a later start", retry: true);
        var earlier = SiteHistoryContent.Inspect(c.Source);
        if (earlier == HistoryContent.Unreadable)
            return Row(context, c, SiteMigrationStatus.Conflict, srcHash, "the earlier history cannot be read; both are kept");
        if (earlier == HistoryContent.Empty)
            return Row(context, c, SiteMigrationStatus.AlreadyDone, destHash, "the earlier history holds no records; the history of the site is kept");
        var current = SiteHistoryContent.Inspect(c.Destination);
        // A run that stopped after it moved the restored file in, and before it wrote the marker, left a database that holds the earlier rows.
        if (current is HistoryContent.Work or HistoryContent.Observations && SiteHistoryContent.Includes(c.Destination, c.Source))
            return Row(context, c, SiteMigrationStatus.AlreadyDone, destHash, "the history of the site holds the earlier history");
        if (current == HistoryContent.Work)
            return Row(context, c, SiteMigrationStatus.Conflict, srcHash, "both histories hold records; both are kept");
        if (current == HistoryContent.Unreadable)
            return Row(context, c, SiteMigrationStatus.Conflict, srcHash, "the history of the site cannot be read; both are kept");
        if (context.DryRun) return Row(context, c, SiteMigrationStatus.Planned, srcHash, "replaces a history without records of work");

        context.Backup();
        var temp = c.Destination + ".migrating";
        void CopyEarlier()
        {
            if (File.Exists(temp)) File.Delete(temp);
            using (var input = new FileStream(c.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                input.CopyTo(output);
            context.Options.Hook?.Invoke("temp-written", c.Destination);
            if (Hash(temp) == srcHash) return;
            File.Delete(temp);
            throw new SiteMigrationVerifyException($"The copy of {c.Destination} did not match its source.");
        }
        CopyEarlier();
        if (current == HistoryContent.Observations)
        {
            try { SiteHistoryContent.CarryOver(c.Destination, temp); }
            // The backup folder holds the replaced database with these rows.
            catch (System.Data.SQLite.SQLiteException) { CopyEarlier(); }
        }
        var hash = Hash(temp);
        try { File.Move(temp, c.Destination, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            File.Delete(temp);
            return Row(context, c, SiteMigrationStatus.Blocked, srcHash, "the database of the site is in use; it is copied at a later start. " + ex.Message, retry: true);
        }
        context.Options.Hook?.Invoke("history-restored", c.Destination);
        return Row(context, c, SiteMigrationStatus.Copied, hash, "restored the earlier history");
    }

    /// <summary>
    /// A shared JSON settings file (settings.json, state\app-state.json) that another app or an earlier run may have written.
    /// Each owned key is decided by itself: an absent key is added, an equal one is accepted, a default gives way to a value of the
    /// user, and two different values of the user are a conflict that keeps the value of the site. A conflict on one key does not
    /// stop the others. A key that a record of this class lists is not touched again, and a listed key that is absent stays absent.
    /// </summary>
    private static MarkerEntry? ProcessMerge(Context context, Candidate c)
    {
        var owned = c.Owned!;
        var exists = File.Exists(c.Destination);
        if (!exists && Directory.Exists(c.Destination))
            return Row(context, c, SiteMigrationStatus.Conflict, HashBytes(c.Content!), "the destination is a folder; kept");
        JsonObject? existing = new JsonObject();
        if (exists)
        {
            try { existing = JsonNode.Parse(File.ReadAllText(c.Destination)) as JsonObject; }
            catch (JsonException) { existing = null; }
        }
        if (existing is null)
            return Row(context, c, SiteMigrationStatus.Conflict, HashBytes(c.Content!), "the destination exists and is not a JSON object; kept");

        var records = context.Marker.Items.Where(m => SamePath(m.Destination, c.Destination)).ToList();
        var own = records.Where(IsOwn).ToList();
        // A record without a key list, as earlier releases wrote it, stands for every key of its source.
        var allOwn = own.Any(m => m.Keys is null && SamePath(m.Source, c.Source));
        var ownKeys = own.SelectMany(m => m.Keys ?? []).ToHashSet(StringComparer.Ordinal);
        var listed = records.SelectMany(m => m.Keys ?? []).ToHashSet(StringComparer.Ordinal);

        // A settings file in which no value is a choice was never set by the user: the app wrote its defaults. A flag that is off then
        // gives way to the earlier flag. When any other value is set, an off flag counts as a choice and stays; the difference is listed.
        var untouched = context.ReplaceDefaults && c.Id == "settings"
            && existing.All(p => SiteMergeRules.IsWrittenByApp(p.Key, p.Value, owned[p.Key]));
        var merge = new Merge(context.ReplaceDefaults, untouched);
        var placed = new SortedSet<string>(ownKeys, StringComparer.Ordinal);
        foreach (var (key, value) in owned)
        {
            var isOwn = allOwn || ownKeys.Contains(key);
            if (!existing.ContainsKey(key))
            {
                if (isOwn) placed.Add(key);
                if (isOwn || listed.Contains(key)) continue;
                existing[key] = value?.DeepClone();
                merge.Written.Add(key);
            }
            else if (isOwn)
            {
                if (!SiteMergeRules.Equal(key, existing[key], value)) merge.Kept.Add(key);
            }
            else if (c.Id == AppStateId) merge.Application(existing, key, value);
            else if (key == "OneClick" && existing[key] is JsonObject current && value is JsonObject earlier)
            {
                foreach (var (name, child) in earlier)
                {
                    if (current.ContainsKey(name)) merge.Value(current, name, name, child, $"{key}.{name}");
                    else
                    {
                        current[name] = child?.DeepClone();
                        merge.Written.Add($"{key}.{name}");
                    }
                }
            }
            else merge.Value(existing, key, key, value, key);
            placed.Add(key);
        }

        // A dry run does not plan a change that only adds empty fields to a value that is equal, when a writer merged the file before.
        // A rename of a property name is always planned: APD reads the exact spelling, so the value is not there before the rename.
        var spellingOnly = context.DryRun && records.Count > 0 && merge.Written.Count > 0 && merge.Written.All(merge.Cosmetic.Contains);
        if (merge.Written.Count > 0 && !spellingOnly)
        {
            var bytes = Encoding.UTF8.GetBytes(ToStable(existing));
            var written = HashBytes(bytes);
            var detail = "adds or replaces keys: " + string.Join(", ", merge.Written);
            if (merge.Replaced.Count > 0) detail += "; " + ReplacedOffMarker + string.Join(", ", merge.Replaced);
            if (merge.Renamed.Count > 0) detail += "; " + RenamedMarker + string.Join(", ", merge.Renamed);
            if (context.DryRun) Row(context, c, SiteMigrationStatus.Planned, written, detail);
            else
            {
                if (exists) context.Backup();
                WriteVerified(c.Destination, bytes, context.Options.Hook, written, overwrite: exists);
                Row(context, c, SiteMigrationStatus.Copied, written, detail);
            }
        }
        var sha = File.Exists(c.Destination) ? Hash(c.Destination) : "";
        if (merge.Conflicts.Count > 0)
        {
            // The backup folder keeps the earlier values that could not replace a value of the site.
            context.Backup();
            Row(context, c, SiteMigrationStatus.Conflict, sha, "the destination has other values for: " + string.Join(", ", merge.Conflicts) + "; both are kept");
        }
        else if (merge.Written.Count == 0 || spellingOnly)
        {
            if (merge.Kept.Count > 0) Row(context, c, SiteMigrationStatus.SourceChanged, sha, "changed since the earlier copy; kept: " + string.Join(", ", merge.Kept));
            else Row(context, c, SiteMigrationStatus.AlreadyDone, sha, "");
        }
        return sha.Length == 0 ? null : new MarkerEntry(c.Id, c.Source, c.Destination, sha, placed.ToList());
    }

    /// <summary>The result of the key by key comparison of one shared JSON file.</summary>
    private sealed class Merge(bool replaceDefaults, bool untouched)
    {
        public List<string> Written { get; } = [];
        public List<string> Replaced { get; } = [];
        public List<string> Conflicts { get; } = [];
        public List<string> Kept { get; } = [];

        /// <summary>Entries of <see cref="Written"/> that only change the spelling or the empty fields of a value that is equal as the apps read it.</summary>
        public HashSet<string> Cosmetic { get; } = new(StringComparer.Ordinal);

        /// <summary>Values in which a property name moves to the spelling of APD.</summary>
        public List<string> Renamed { get; } = [];

        /// <summary>One value that both sides hold.</summary>
        public void Value(JsonObject current, string name, string rule, JsonNode? earlier, string label)
        {
            var value = current[name];
            if (SiteMergeRules.Equal(rule, value, earlier))
            {
                // The other app can spell a property name in another case, which APD does not read.
                if (replaceDefaults && rule is not ("SiteCode" or "ProviderMachine") && !SiteMergeRules.IsDefault(rule, earlier) && Canonical(value) != Canonical(earlier))
                {
                    var renamed = SpellingDiffers(value, earlier);
                    Take(current, name, earlier, label);
                    if (renamed) Renamed.Add(label);
                    else Cosmetic.Add(label);
                }
            }
            else if (SiteMergeRules.IsDefault(rule, earlier)) return;
            else if (replaceDefaults && SiteMergeRules.IsReplaceable(rule, value)) Take(current, name, earlier, label);
            else if (replaceDefaults && untouched && SiteMergeRules.IsAllOff(rule, value)) Take(current, name, earlier, label);
            else if (replaceDefaults && value is JsonObject site && earlier is JsonObject from && SiteMergeRules.MergesChildren(rule)) Children(site, from, rule, label);
            else Conflicts.Add(Describe(label, value, earlier));
        }

        /// <summary>
        /// True when a property of <paramref name="site"/> has the name of <paramref name="earlier"/> only in another case, and the exact name
        /// of the earlier data is not in the object as well. APD reads the exact name, so such a value is not read until it is renamed.
        /// </summary>
        private static bool SpellingDiffers(JsonNode? site, JsonNode? earlier)
        {
            if (site is JsonObject a && earlier is JsonObject b)
            {
                foreach (var (name, child) in a)
                {
                    if (b.TryGetPropertyValue(name, out var same)) { if (SpellingDiffers(child, same)) return true; continue; }
                    var other = b.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
                    if (other is not null && !a.ContainsKey(other)) return true;
                }
            }
            return false;
        }

        private static string Short(JsonNode? node)
        {
            // A value that holds a property with a secret name, at any depth, shows without that property.
            var shown = node?.DeepClone();
            if (shown is not null) Sanitize(shown, "", []);
            var text = shown is null ? "absent" : shown.ToJsonString();
            return text.Length > 60 ? text[..60] + "..." : text;
        }

        /// <summary>The label with both values, so the user sees what to set. A name that looks like a secret shows no value.</summary>
        private static string Describe(string label, JsonNode? site, JsonNode? earlier) =>
            SecretName.IsMatch(label) ? label : $"{label} (site {Short(site)}, earlier {Short(earlier)})";

        /// <summary>Adds a note for each off flag of <paramref name="site"/> that the earlier data turns on.</summary>
        private void NoteOffFlags(JsonNode? site, JsonNode? earlier, string label)
        {
            if (site is JsonObject a && earlier is JsonObject b)
            {
                foreach (var (name, child) in b)
                {
                    var own = a.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
                    if (own is not null) NoteOffFlags(a[own], child, $"{label}.{name}");
                }
            }
            else if (SiteMergeRules.HasExplicitOff(site) && !SiteMergeRules.Equal(label, site, earlier)) Replaced.Add(Describe(label, site, earlier));
        }

        /// <summary>The fields of an object that the user changed stay. A field that is absent or empty in the site takes the earlier value.</summary>
        private void Children(JsonObject site, JsonObject from, string rule, string label)
        {
            foreach (var (childName, child) in from)
            {
                var childRule = rule + "." + childName;
                var own = site.ContainsKey(childName) ? childName
                    : site.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, childName, StringComparison.OrdinalIgnoreCase));
                if (own is not null && own != childName)
                {
                    // The other app spelled the name in another case, which APD does not read: the value moves to the spelling of APD.
                    // This counts as a change, so the file is written even when no other key changes.
                    var moved = site[own];
                    site.Remove(own);
                    site[childName] = moved;
                    Written.Add($"{label}.{childName} (spelling)");
                    Renamed.Add($"{label}.{childName}");
                    own = childName;
                }
                if (own is null)
                {
                    if (SiteMergeRules.IsDefault(childRule, child)) continue;
                    site[childName] = child?.DeepClone();
                    Written.Add($"{label}.{childName}");
                }
                else Value(site, own, childRule, child, $"{label}.{childName}");
            }
        }

        private void Take(JsonObject current, string name, JsonNode? earlier, string label)
        {
            NoteOffFlags(current[name], earlier, label);
            current[name] = earlier?.DeepClone();
            Written.Add(label);
        }

        /// <summary>One application of app-state.json: field by field, and destination by destination inside a field.</summary>
        public void Application(JsonObject current, string id, JsonNode? earlier)
        {
            if (current[id] is JsonObject entry && earlier is JsonObject from)
            {
                foreach (var (field, value) in from) Field(entry, field, value, $"{id}.{field}", nested: true);
            }
            else Field(current, id, earlier, id, nested: false);
        }

        private void Field(JsonObject target, string name, JsonNode? earlier, string label, bool nested)
        {
            if (SiteMergeRules.IsDefault(name, earlier)) return;
            var value = target[name];
            // The app writes false and 0 for a flag that was never set, so in app-state they stand for absent.
            if (SiteMergeRules.IsReplaceable(name, value) || SiteMergeRules.IsDefault(name, value)) Take(target, name, earlier, label);
            else if (nested && value is JsonObject inner && earlier is JsonObject source)
            {
                foreach (var (key, child) in source) Field(inner, key, child, $"{label}.{key}", nested: false);
            }
            else if (!SiteMergeRules.Equal(name, value, earlier)) Conflicts.Add(label);
        }
    }

    /// <summary>Compact JSON with object keys in ordinal order, so two equal values compare equal.</summary>
    internal static string Canonical(JsonNode? node)
    {
        switch (node)
        {
            case null: return "null";
            case JsonObject obj:
                return "{" + string.Join(",", obj.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value))) + "}";
            case JsonArray arr:
                return "[" + string.Join(",", arr.Select(Canonical)) + "]";
            default:
                return node.ToJsonString();
        }
    }

    // ---- copy with verification ----

    private sealed class SiteMigrationVerifyException(string message) : Exception(message);

    private static void CopyVerified(string source, string destination, string expectedHash, Action<string, string>? hook, bool overwrite = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".migrating";
        if (File.Exists(temp)) File.Delete(temp);
        using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            input.CopyTo(output);
        FinishCopy(temp, destination, expectedHash, hook, overwrite);
    }

    private static void WriteVerified(string destination, byte[] content, Action<string, string>? hook, string? expectedHash = null, bool overwrite = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".migrating";
        if (File.Exists(temp)) File.Delete(temp);
        File.WriteAllBytes(temp, content);
        FinishCopy(temp, destination, expectedHash ?? HashBytes(content), hook, overwrite);
    }

    private static void FinishCopy(string temp, string destination, string expectedHash, Action<string, string>? hook, bool overwrite = false)
    {
        hook?.Invoke("temp-written", destination);
        var actual = Hash(temp);
        if (actual != expectedHash)
        {
            File.Delete(temp);
            throw new SiteMigrationVerifyException($"The copy of {destination} did not match its source (expected {expectedHash}, got {actual}). The old files stay in use.");
        }
        File.Move(temp, destination, overwrite);
        if (Hash(destination) != expectedHash)
            throw new SiteMigrationVerifyException($"The copy {destination} did not verify after the move.");
    }

    // ---- extraction ----

    private static JsonObject ExtractSiteSettings(JsonObject settings, string monitorConfigPath, out List<string> dropped)
    {
        var result = new JsonObject();
        foreach (var key in new[] { "SiteCode", "ProviderMachine", "DiscoverySource", "DiscoverySqlServer", "DiscoverySqlDatabase", "SiteDatabaseSignIn", "FileShareRoot", "ContentDistribution", "DistributionOverrides", "Wsus", "SiteHygiene", "SiteHygieneLive" })
            if (settings[key] is JsonNode n) result[key] = n.DeepClone();
        if (settings["OneClick"] is JsonObject oc)
        {
            var one = new JsonObject();
            foreach (var key in new[] { "Destinations", "DefaultDestinations" })
                if (oc[key] is JsonNode n) one[key] = n.DeepClone();
            if (one.Count > 0) result["OneClick"] = one;
        }
        if (File.Exists(monitorConfigPath))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(monitorConfigPath)) is JsonObject mc && mc["SiteCode"] is JsonValue v && v.TryGetValue<string>(out var sc))
                    result["CveMonitorSiteCode"] = sc;
            }
            catch (JsonException) { }
        }
        dropped = [];
        Sanitize(result, "", dropped);
        return result;
    }

    private static JsonObject? ExtractAppState(JsonObject settings)
    {
        if (settings["AppStates"] is not JsonObject states || states.Count == 0) return null;
        var result = new JsonObject();
        foreach (var (id, node) in states)
        {
            if (node is not JsonObject app) continue;
            var o = new JsonObject();
            foreach (var key in new[] { "CurrentVersion", "LastStaged", "Published", "NotSupported" })
                if (app[key] is JsonNode n) o[key] = n.DeepClone();
            Sanitize(o, "", new List<string>());
            if (o.All(p => SiteMergeRules.IsDefault(p.Key, p.Value))) continue;
            result[id] = o;
        }
        return result.Count == 0 ? null : result;
    }

    /// <summary>Removes every property whose name looks like a secret, at any depth. A secret never reaches a site folder.</summary>
    internal static void Sanitize(JsonNode? node, string path, List<string> dropped)
    {
        if (node is JsonObject obj)
        {
            foreach (var name in obj.Select(p => p.Key).ToList())
            {
                if (SecretName.IsMatch(name)) { obj.Remove(name); dropped.Add(path + name); continue; }
                Sanitize(obj[name], path + name + ".", dropped);
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var child in arr) Sanitize(child, path, dropped);
        }
    }

    internal static string ToStable(JsonNode node) =>
        node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n";

    // ---- marker ----

    /// <summary>One record of migration.json. Node is the record as read, with the fields that another writer added.</summary>
    private sealed record MarkerEntry(string Id, string Source, string Destination, string Sha256, IReadOnlyList<string>? Keys, JsonObject? Node = null);

    private sealed record Marker(JsonObject Root, List<MarkerEntry> Items, string? CompletedUtc, string? StartedUtc);

    private static bool IsOwn(MarkerEntry entry) => SiteGroups.ContainsKey(entry.Id);

    private static bool SamePath(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static JsonNode? Property(JsonObject node, string name) =>
        node.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static string? TextOf(JsonObject node, string name) =>
        Property(node, name) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Starts the Detail of the row that tells a journal was renamed.</summary>
    /// <summary>Marks a planned or copied settings row in which a property name moves to the spelling of APD.</summary>
    internal const string RenamedMarker = "renames the spelling of: ";

    internal const string JournalRenamed = "the journal could not be read and was kept as ";

    /// <summary>
    /// The marker for a run. A journal that exists and cannot be read after the retries is renamed (migration.json.unreadable-time) and
    /// kept, so the run goes on with a new journal and the records in the old file stay for the user. A dry run changes nothing.
    /// </summary>
    private static Marker ReadOrQuarantineMarker(SiteMigrationOptions o, string siteFolder, bool dryRun, List<SiteMigrationItem> items)
    {
        var path = Path.Combine(siteFolder, MarkerFileName);
        try { return ReadMarkerStrict(path); }
        catch (IOException) when (dryRun) { return ReadMarkerFrom(new JsonObject()); }
        catch (IOException)
        {
            var target = path + ".unreadable-" + o.UtcNow().ToUniversalTime().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            for (var n = 2; File.Exists(target); n++) target = path + ".unreadable-" + n;
            File.Move(path, target);
            items.Add(new SiteMigrationItem("migration.json", "site", path, target, "", SiteMigrationStatus.AlreadyDone, JournalRenamed + target));
            return ReadMarkerFrom(new JsonObject());
        }
    }

    /// <summary>The marker for a decision. A file that cannot be read counts as empty here; a write never uses this.</summary>
    private static Marker ReadMarker(string path)
    {
        try { return ReadMarkerStrict(path); }
        catch (IOException) { return ReadMarkerFrom(new JsonObject()); }
    }

    /// <summary>
    /// The marker for a write. A missing file is an empty marker. A file that exists and cannot be read as a JSON object, after
    /// retries, throws: a write from an empty marker would drop the records of the other writers.
    /// </summary>
    private static Marker ReadMarkerStrict(string path)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (!File.Exists(path)) return ReadMarkerFrom(new JsonObject());
            if (SiteSettingsSplit.ReadObject(path) is { } root) return ReadMarkerFrom(root);
            Thread.Sleep(100 * (attempt + 1));
        }
        throw new IOException($"The migration journal {path} exists and cannot be read. Nothing was written to it.");
    }

    private static Marker ReadMarkerFrom(JsonObject root)
    {
        List<JsonObject> nodes = Property(root, "items") switch
        {
            JsonArray array => array.OfType<JsonObject>().ToList(),
            JsonObject single => [single],
            _ => [],
        };
        var entries = new List<MarkerEntry>();
        foreach (var node in nodes)
        {
            IReadOnlyList<string>? keys = Property(node, "keys") switch
            {
                JsonArray array => array.Select(k => k is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList(),
                JsonValue v when v.TryGetValue<string>(out var one) => [one],
                _ => null,
            };
            entries.Add(new MarkerEntry(TextOf(node, "id") ?? "", TextOf(node, "source") ?? "", TextOf(node, "destination") ?? "", TextOf(node, "sha256") ?? "", keys, node));
        }
        return new Marker(root, entries, TextOf(root, "completedUtc"), TextOf(root, "startedUtc"));
    }

    private static JsonObject ToNode(MarkerEntry entry, MarkerEntry? replaced)
    {
        var node = replaced?.Node is { } old ? (JsonObject)old.DeepClone() : new JsonObject();
        node["id"] = entry.Id;
        node["source"] = entry.Source;
        node["destination"] = entry.Destination;
        node["sha256"] = entry.Sha256;
        if (entry.Keys is not null)
        {
            var keys = entry.Keys.Concat(replaced?.Keys ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            node["keys"] = new JsonArray(keys.Select(k => (JsonNode)JsonValue.Create(k)!).ToArray());
        }
        return node;
    }

    /// <summary>
    /// The marker lists every copied file with its hash. It is the journal: written after each copy, so a crash leaves
    /// a true record. A record of this class replaces only its own earlier record of the same destination; records and fields
    /// of other writers stay. The file changes only when its content changes, so a second run does not touch it.
    /// </summary>
    private static void WriteMarker(SiteMigrationOptions o, string siteFolder, List<MarkerEntry> done, bool complete, List<SiteMigrationItem> items)
    {
        // Another app can add a record while this run copies: read the file again right before the write, so that record stays.
        var previous = ReadOrQuarantineMarker(o, siteFolder, false, items);
        var merged = previous.Items
            .Where(p => !IsOwn(p) || !done.Any(d => SamePath(d.Destination, p.Destination)))
            .Select(p => (p.Destination, p.Id, Node: p.Node!))
            .Concat(done.Select(d => (d.Destination, d.Id, Node: ToNode(d, previous.Items.LastOrDefault(p => IsOwn(p) && SamePath(p.Destination, d.Destination))))))
            .OrderBy(m => m.Destination, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Id, StringComparer.Ordinal)
            .ToList();

        static string Content(IEnumerable<JsonObject> nodes) => string.Join("\n", nodes.Select(Canonical).Order(StringComparer.Ordinal));
        var path = Path.Combine(siteFolder, MarkerFileName);
        var same = Content(previous.Items.Select(p => p.Node!)) == Content(merged.Select(m => m.Node));
        if (File.Exists(path) && same && (previous.CompletedUtc is not null || !complete)) return;
        var now = UtcText(o.UtcNow());
        var root = (JsonObject)previous.Root.DeepClone();
        root["schemaVersion"] ??= 1;
        root["kind"] ??= LegacyMarker;
        root["startedUtc"] = previous.StartedUtc ?? now;
        root["completedUtc"] = previous.CompletedUtc ?? (complete ? now : null);
        root["keepOldFilesUntil"] ??= "the release after the one that switches the stores (Q-112d); a later cleanup needs the owner's approval";
        root["items"] = new JsonArray(merged.Select(m => (JsonNode)m.Node.DeepClone()).ToArray());
        var temp = path + ".tmp";
        Directory.CreateDirectory(siteFolder);
        File.WriteAllText(temp, ToStable(root), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    // ---- hashing ----

    public static string Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string HashBytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
