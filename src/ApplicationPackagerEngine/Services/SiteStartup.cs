using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ApplicationPackagerEngine.Services;

/// <summary>What the start of the app decided about the site layout.</summary>
/// <param name="ActiveFolder">The active site folder name, or null when the single-site layout stays in use.</param>
/// <param name="Source">Where the choice came from: an environment variable name, active-site.json, "settings" or "none".</param>
/// <param name="Migration">The migration report of this start, or null when no migration ran.</param>
/// <param name="Notice">A text for the user about their data, or null. Data messages stay until <see cref="SiteStartup.AcknowledgeNotice"/>.</param>
public sealed record SiteStartupResult(string? ActiveFolder, string Source, SiteMigrationReport? Migration, string? Notice)
{
    /// <summary>The ids of the stored messages that <see cref="Notice"/> holds. Pass them to <see cref="SiteStartup.AcknowledgeNotice"/> after the user saw the text.</summary>
    public IReadOnlyList<string> NoticeIds { get; init; } = [];
}

/// <summary>
/// The first step of the app, before any store is read. It runs the migration of the single-site data once
/// (copy, verify by SHA-256, keep the old files), chooses the active site and makes it the process site.
/// The order of choice is the contract's: SUITE_CM_SITECODE, APP_PACKAGER_SITE, active-site.json, then the site code of settings.json.
/// Other apps write migration.json into the same site folders, so a marker alone does not show that APD copied its data:
/// a site is finished when APD's own stamp exists, or when a dry run of the migration finds nothing left to copy.
/// A failed first migration leaves the single-site layout in use: the old files stay the live files.
/// </summary>
public static class SiteStartup
{
    public const string KeptListFileName = "apd-data-kept-both.txt";
    private const string LockFileName = "apd-migration.lock";

    /// <summary>The result of the latest <see cref="Initialize"/> in this process, for the notice that the window shows.</summary>
    public static SiteStartupResult? Last { get; private set; }

    private static string? _lastDataRoot;

    /// <summary>How long a start waits for another process that copies data. A caller on the UI thread passes a short time or runs this on another thread.</summary>
    public static readonly TimeSpan DefaultLockWait = TimeSpan.FromSeconds(60);

    public static SiteStartupResult Initialize(string? settingsRoot = null, string? legacyRoot = null, string? dataRoot = null, Func<string, string?>? getEnvironmentVariable = null, TimeSpan? lockWait = null, bool countStarts = true)
    {
        dataRoot ??= SiteDataPaths.DataRoot;
        var result = InitializeCore(settingsRoot ?? AppDataPaths.Root, legacyRoot ?? AppDataPaths.LegacyRoot, dataRoot,
            getEnvironmentVariable ?? Environment.GetEnvironmentVariable, lockWait ?? DefaultLockWait, countStarts);
        _lastDataRoot = dataRoot;
        Last = result;
        return result;
    }

    /// <summary>
    /// The user saw the notice of the latest start: its data messages are not shown again. Pass the ids of the messages that were shown
    /// (<see cref="SiteStartupResult.NoticeIds"/>); a message that was added while the notice was open stays pending. With no ids, every pending message.
    /// </summary>
    public static void AcknowledgeNotice(string? dataRoot = null, IEnumerable<string>? ids = null)
    {
        if ((dataRoot ?? _lastDataRoot) is not { } root) return;
        try { SiteDataNotices.Acknowledge(root, ids); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static SiteStartupResult InitializeCore(string settingsRoot, string legacyRoot, string dataRoot, Func<string, string?> getEnvironmentVariable, TimeSpan lockWait, bool countStarts)
    {
        SiteContext.UseDataRoot(dataRoot);

        var settings = SiteSettingsSplit.ReadObject(Path.Combine(settingsRoot, "settings.json"));
        var saved = settings?["SiteCodeSaved"] is JsonValue sv && sv.TryGetValue<bool>(out var b) && b;
        var legacyCode = settings?["SiteCode"] is JsonValue cv && cv.TryGetValue<string>(out var s) ? s : null;
        var legacyProvider = settings?["ProviderMachine"] is JsonValue pv && pv.TryGetValue<string>(out var ps) ? ps : null;
        var hasLegacySite = saved && SiteDataPaths.IsValidSiteCode(legacyCode);

        // 1. Migration of the single-site data into one site.
        var migration = new Migration();
        if (hasLegacySite)
            migration = Migrate(settingsRoot, legacyRoot, dataRoot, legacyCode!.ToUpperInvariant(), settings!, lockWait, countStarts);
        if (migration.KeepSingleSite)
        {
            SiteContext.Deactivate();
            return Result(null, "none", dataRoot, migration);
        }

        // 2. The active site.
        var active = SiteDataPaths.GetActiveSite(dataRoot, getEnvironmentVariable);
        string? folder = null;
        var matchedProvider = false;
        var source = "none";
        if (active is not null)
        {
            if (Directory.Exists(SiteDataPaths.GetSiteFolder(active.FolderName, dataRoot: dataRoot)))
            {
                folder = active.FolderName;
                source = active.Source;
            }
            else if (active.Source is SiteDataPaths.SuiteSiteVariable or SiteDataPaths.AppSiteVariable)
            {
                // The launcher names a site that has no folder yet: create it with the launcher's provider.
                SiteDataPaths.TryParseFolderName(active.FolderName, out var parsed);
                var provider = getEnvironmentVariable("SUITE_CM_PROVIDER")?.Trim();
                var created = SiteCatalog.Create(parsed!.SiteCode, provider, dataRoot: dataRoot);
                folder = created.FolderName;
                source = active.Source;
            }
        }
        if (folder is null && hasLegacySite)
        {
            // A code can have more than one folder (AB1, AB1~2): the provider of the settings picks the folder.
            var (known, ambiguous) = Choose(legacyCode!.ToUpperInvariant(), legacyProvider, dataRoot);
            if (known is not null)
            {
                folder = known.FolderName;
                source = "settings";
                matchedProvider = !ambiguous;
            }
        }
        if (folder is null)
        {
            SiteContext.Deactivate();
            return Result(null, "none", dataRoot, migration);
        }

        SiteContext.Activate(folder, dataRoot);
        if (source == "settings")
        {
            // Tools that start directly read active-site.json; the first start writes it.
            try { SiteCatalog.WriteActiveSite(folder, dataRoot); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            // The provider of the single site is listed in site.json when the migration wrote it without one.
            if (matchedProvider && !string.IsNullOrWhiteSpace(legacyProvider))
            {
                try { SiteCatalog.AddProvider(folder, legacyProvider!, dataRoot); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return Result(folder, source, dataRoot, migration);
    }

    /// <summary>The outcome of the migration step. Message is a text for this start only.</summary>
    private sealed record Migration(SiteMigrationReport? Report = null, string? Message = null, bool KeepSingleSite = false);

    /// <summary>The site that receives the data: its code, its folder (AB1 or AB1~2) and the provider that the earlier data names.</summary>
    private sealed record Target(string SiteCode, string Folder, string? Provider);

    private static SiteStartupResult Result(string? folder, string source, string dataRoot, Migration migration)
    {
        var texts = new List<string>();
        var ids = new List<string>();
        if (migration.Message is not null) texts.Add(migration.Message);
        foreach (var (id, text) in SiteDataNotices.Pending(dataRoot))
        {
            ids.Add(id);
            texts.Add(text);
        }
        return new SiteStartupResult(folder, source, migration.Report, texts.Count == 0 ? null : string.Join("\n\n", texts)) { NoticeIds = ids };
    }

    private static Migration Migrate(string settingsRoot, string legacyRoot, string dataRoot, string settingsCode, JsonObject settings, TimeSpan lockWait, bool countStarts)
    {
        if (Decide(settingsRoot, legacyRoot, dataRoot, settingsCode, settings) is not { } first) return new Migration();
        // A first copy that gave up keeps the single-site layout and does not run or plan again. Deleting the marker tries again.
        if (File.Exists(Path.Combine(SiteDataPaths.GetSiteFolder(first.Folder, dataRoot: dataRoot), GaveUpFileName))) return new Migration(KeepSingleSite: true);
        // Two processes that start at once must not copy at the same time. The second one decides again after the first.
        using var held = AcquireLock(dataRoot, lockWait);
        if (held is null)
        {
            // The other process still copies. A site with no data of the app stays out of use, so the app does not open an empty site.
            var used = InUse(SiteDataPaths.GetSiteFolder(first.Folder, dataRoot: dataRoot));
            var wait = "Another window or tool is copying the earlier data into the per-site layout. Nothing was changed. Close the other window or tool and start App Packager Desktop again.";
            return new Migration(null, wait, KeepSingleSite: !used);
        }
        if (Decide(settingsRoot, legacyRoot, dataRoot, settingsCode, settings) is not { } target) return new Migration();

        var siteFolder = SiteDataPaths.GetSiteFolder(target.Folder, dataRoot: dataRoot);
        var usedBefore = InUse(siteFolder);
        // The first copy brings the history file itself, so a copy that stops after it must not count as use. The marker stays until a run ends clean.
        if (!usedBefore) WriteFirstCopyMarker(siteFolder);
        var report = SiteDataMigration.Run(new SiteMigrationOptions
        {
            Root = settingsRoot,
            LegacyRoot = legacyRoot,
            DataRoot = dataRoot,
            TargetSite = target.SiteCode,
            TargetFolder = target.Folder,
            Provider = target.Provider,
        });

        NoticeJournal(dataRoot, target, report);
        var unfinished = report.Outcome == "Failed" || report.Items.Any(i => i.Retry);
        // A run that ends clean starts the count again. Only the start of the app counts: a build or a save in the app does not.
        if (!unfinished)
        {
            CountAttempt(dataRoot, target.Folder, reset: true);
            DeleteFirstCopyMarker(siteFolder);
        }
        else
        {
            if (!usedBefore) RemoveMarkerOnlyFolder(siteFolder);
            // A file that stays unreadable or in use must not make every start copy again and show the same message.
            if (countStarts && CountAttempt(dataRoot, target.Folder) >= MaxAttempts)
                return GiveUp(settingsRoot, legacyRoot, dataRoot, settingsCode, target, report, usedBefore);
        }

        if (report.Outcome == "Failed")
        {
            var detail = report.Items.FirstOrDefault(i => i.Status == SiteMigrationStatus.Failed)?.Detail;
            // A site that the app already used stays in use, so the work done in it stays visible.
            return usedBefore
                ? new Migration(report, $"The earlier data for ConfigMgr site {target.SiteCode} could not be copied. Nothing was deleted. App Packager Desktop tries again at the next start. {detail}")
                : new Migration(report, "The data for the site could not be copied into the per-site layout. The earlier data stays in use and nothing was changed. " + detail, KeepSingleSite: true);
        }

        // A first migration with a file in use is not complete: the earlier data stays the live data until it is.
        return new Migration(report, AfterRun(dataRoot, target, settingsCode, report, usedBefore), KeepSingleSite: !usedBefore && report.Items.Any(i => i.Retry));
    }

    /// <summary>The steps after a run: the list of differences, the notices, the provider of the site. Returns the message for this start.</summary>
    private static string? AfterRun(string dataRoot, Target target, string settingsCode, SiteMigrationReport report, bool usedBefore)
    {
        var copied = report.Items.Any(i => i.Status == SiteMigrationStatus.Copied);
        string? message = null;
        ReportKept(dataRoot, target, report);
        if (report.Items.Any(i => i.Retry))
            message = "Some data was not copied into the per-site layout because a file is in use. Both copies are kept. App Packager Desktop tries again at the next start.";
        if (copied && usedBefore)
        {
            var backup = report.BackupFolder is null ? "" : $" The site files from before this copy are in {report.BackupFolder}.";
            SiteDataNotices.Add(dataRoot, "restored:" + target.Folder,
                $"App Packager Desktop copied earlier data into ConfigMgr site {target.SiteCode}. This data was not copied before.{backup}");
        }
        if (copied && target.SiteCode != settingsCode)
            SiteDataNotices.Add(dataRoot, "moved:" + target.Folder,
                $"Your earlier data belongs to ConfigMgr site {target.SiteCode} and was copied to that site. Select {target.SiteCode} in the site list to see it.");
        if (target.Provider is { Length: > 0 } provider && copied)
        {
            try { SiteCatalog.AddProvider(target.Folder, provider, dataRoot); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return message;
    }

    /// <summary>A journal that could not be read was renamed and kept: tell the user once, with the name of the kept file.</summary>
    private static void NoticeJournal(string dataRoot, Target target, SiteMigrationReport report)
    {
        foreach (var item in report.Items.Where(i => i.Id == "migration.json" && i.Detail.StartsWith(SiteDataMigration.JournalRenamed, StringComparison.Ordinal)))
            SiteDataNotices.Add(dataRoot, "journal:" + item.Destination,
                $"The migration journal of ConfigMgr site {target.SiteCode} could not be read. It was kept as {item.Destination}, and App Packager Desktop started a new one. Nothing was deleted.");
    }

    private const int MaxAttempts = 5;
    private const string AttemptsFileName = "apd-migration-attempts.json";
    private const string NotCopiedFileName = "apd-data-not-copied.txt";

    /// <summary>Counts one start that ended with a failure or a file in use for a site folder and returns the count. With reset, forgets the count.</summary>
    private static int CountAttempt(string dataRoot, string folder, bool reset = false)
    {
        var path = Path.Combine(dataRoot, AttemptsFileName);
        var node = SiteSettingsSplit.ReadObject(path) ?? new JsonObject();
        var count = node[folder] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
        if (reset)
        {
            if (!node.Remove(folder)) return 0;
            count = 0;
        }
        else node[folder] = ++count;
        try
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, SiteDataMigration.ToStable(node), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return count;
    }

    /// <summary>
    /// The failure lasted for several starts. A notice names the earlier files that were not copied, with the full list in a file. A site
    /// that the app already used gets the stamp, which ends the repeated copy. A site that the app did not use yet stays out of use:
    /// the earlier data stays the live data until the files copy.
    /// </summary>
    private static Migration GiveUp(string settingsRoot, string legacyRoot, string dataRoot, string settingsCode, Target target, SiteMigrationReport report, bool usedBefore)
    {
        // The real run stops at the first failing item. The dry run goes on after it, so the later differences and files are found too.
        var plan = SiteDataMigration.Plan(new SiteMigrationOptions
        {
            Root = settingsRoot,
            LegacyRoot = legacyRoot,
            DataRoot = dataRoot,
            TargetSite = target.SiteCode,
            TargetFolder = target.Folder,
            Provider = target.Provider,
            KeepGoing = true,
        });
        var known = report.Items.Select(i => (i.Id, i.Source)).ToHashSet();
        var merged = report with { Items = report.Items.Concat(plan.Items.Where(i => !known.Contains((i.Id, i.Source)))).ToList() };
        AfterRun(dataRoot, target, settingsCode, merged, usedBefore);
        var left = merged.Items
            .Where(i => i.Status is SiteMigrationStatus.Failed or SiteMigrationStatus.Planned || i.Retry)
            .Select(i => i.Source).Where(source => source.Length > 0 && !source.StartsWith('(')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var folder = SiteDataPaths.GetSiteFolder(target.Folder, dataRoot: dataRoot);
        var list = Path.Combine(folder, NotCopiedFileName);
        try
        {
            Directory.CreateDirectory(folder);
            // A failure can come from a row that has no earlier file (the journal): then the list names what failed.
            var failed = merged.Items.Where(i => i.Status == SiteMigrationStatus.Failed || i.Retry).Select(i => $"{i.Id}: {i.Detail}").Distinct().ToList();
            var what = left.Count > 0
                ? $"could not copy {left.Count} earlier files into ConfigMgr site {target.SiteCode} in {MaxAttempts} starts, for example {string.Join("; ", left.Take(3).Select(Path.GetFileName))}"
                : $"could not finish the copy into ConfigMgr site {target.SiteCode} in {MaxAttempts} starts: {string.Join("; ", failed.Take(3))}";
            File.WriteAllText(list, "Earlier files that were not copied. Nothing was deleted.\r\n" + string.Join("\r\n", left.Count > 0 ? left : failed) + "\r\n", new UTF8Encoding(false));
            var how = usedBefore
                ? $"Fix the file or close the program that uses it, then delete {Path.Combine(folder, SiteDataMigration.StampFileName)} and start the app again."
                : $"App Packager Desktop keeps using the earlier data and does not try again. To try again, fix the file and delete {Path.Combine(folder, GaveUpFileName)}.";
            // The notice comes first: when the stamp is written, no later start repeats it.
            SiteDataNotices.Add(dataRoot, "gave-up:" + target.Folder,
                $"App Packager Desktop {what}. The list is in {list}. Nothing was deleted. {how}");
            if (usedBefore) SiteDataMigration.WriteStamp(folder, target.SiteCode, DateTime.UtcNow);
            else File.WriteAllText(Path.Combine(folder, GaveUpFileName), "App Packager Desktop gave up copying the earlier data. It keeps the single-site layout. Delete this file to try again.\r\n", new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // The count starts again even when the marker could not be written: the next try is five starts away, not the next start.
        CountAttempt(dataRoot, target.Folder, reset: true);
        return new Migration(report, null, KeepSingleSite: !usedBefore);
    }

    private const string GaveUpFileName = "apd-data-gave-up.txt";

    internal const string FirstCopyFileName = "apd-data-first-copy.txt";

    /// <summary>
    /// True when the app already works in the site folder: it holds its history, and the first copy that brings that history is over. A first
    /// copy that stopped after the history file leaves the marker, so the earlier data stays the live data until a run ends clean.
    /// </summary>
    private static bool InUse(string siteFolder) =>
        File.Exists(Path.Combine(siteFolder, SiteContext.Areas.Results, SiteHistoryDatabase.FileName)) && !File.Exists(Path.Combine(siteFolder, FirstCopyFileName));

    private static void DeleteFirstCopyMarker(string siteFolder)
    {
        try { File.Delete(Path.Combine(siteFolder, FirstCopyFileName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A run that failed before it wrote anything leaves a folder with the marker alone: remove both.</summary>
    internal static void RemoveMarkerOnlyFolder(string siteFolder)
    {
        try
        {
            var entries = Directory.GetFileSystemEntries(siteFolder);
            if (entries.Length == 1 && Path.GetFileName(entries[0]) == FirstCopyFileName)
            {
                File.Delete(entries[0]);
                Directory.Delete(siteFolder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void WriteFirstCopyMarker(string siteFolder)
    {
        try
        {
            Directory.CreateDirectory(siteFolder);
            var path = Path.Combine(siteFolder, FirstCopyFileName);
            if (!File.Exists(path)) File.WriteAllText(path, "The first copy of the earlier data into this site is not finished.", new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Writes the list of what differs on both sides, and a message that names the list. A list that did not change is not reported again.</summary>
    private static void ReportKept(string dataRoot, Target target, SiteMigrationReport report)
    {
        var siteCode = target.SiteCode;
        var kept = report.Items.Where(i => i.Status == SiteMigrationStatus.Conflict || (i.Status == SiteMigrationStatus.Blocked && !i.Retry)).ToList();
        // A flag that was off in the site and is on in the earlier data takes the earlier value; the user sees the old value here.
        var taken = report.Items.Where(i => i.Status == SiteMigrationStatus.Copied && i.Detail.Contains(SiteDataMigration.ReplacedOffMarker, StringComparison.Ordinal)).ToList();
        if (kept.Count == 0 && taken.Count == 0) return;
        var text = new StringBuilder($"Data that was not copied into ConfigMgr site {siteCode}. Nothing was deleted.\r\n");
        var identity = new StringBuilder(target.Folder);
        foreach (var item in kept)
        {
            var shared = item.Id is "settings" or "app-state";
            var earlier = shared && report.BackupFolder is not null
                ? Path.Combine(report.BackupFolder, item.Id == "settings" ? SiteDataMigration.EarlierSettingsFileName : SiteDataMigration.EarlierAppStateFileName)
                : item.Source;
            text.Append("\r\n");
            if (item.Destination.Length > 0) text.Append("In use now:   ").Append(item.Destination).Append("\r\n");
            text.Append("Earlier data: ").Append(earlier).Append("\r\n");
            text.Append("Reason:       ").Append(item.Detail).Append("\r\n");
            identity.Append('|').Append(item.Source).Append('|').Append(item.Destination).Append(shared ? item.Detail : "");
        }
        foreach (var item in taken)
        {
            var at = item.Detail.IndexOf(SiteDataMigration.ReplacedOffMarker, StringComparison.Ordinal);
            text.Append("\r\nTaken from the earlier data in ").Append(item.Destination).Append(" (the site files from before are in ")
                .Append(report.BackupFolder ?? "the backup").Append("):\r\n  ").Append(item.Detail[(at + SiteDataMigration.ReplacedOffMarker.Length)..]).Append("\r\n");
            identity.Append("|taken|").Append(item.Detail[at..]);
        }
        var list = Path.Combine(SiteDataPaths.GetSiteFolder(target.Folder, dataRoot: dataRoot), KeptListFileName);
        try { File.WriteAllText(list, text.ToString(), new UTF8Encoding(false)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var id = "kept:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString())));
        SiteDataNotices.Add(dataRoot, id,
            kept.Count == 0
                ? $"Some off settings of the site were turned on from the earlier data. The old values are in {list}."
                : $"Some data was not copied into the per-site layout because a file differs or is in use. Both copies are kept. The list is in {list}.");
    }

    /// <summary>The site that needs a migration now, or null. Writes only a missing stamp and the message about an unknown site.</summary>
    private static Target? Decide(string settingsRoot, string legacyRoot, string dataRoot, string settingsCode, JsonObject settings)
    {
        // The single-site data goes to one site folder only. A folder that APD copied into keeps it, whatever settings.json names now:
        // that code mirrors the last selection. A second folder of the same code (AB1~2) can hold it as well.
        var holders = SiteCatalog.List(dataRoot)
            .Select(site => (site.SiteCode, site.FolderName, Folder: SiteDataPaths.GetSiteFolder(site.FolderName, dataRoot: dataRoot)))
            .Where(site => File.Exists(Path.Combine(site.Folder, SiteDataMigration.StampFileName)) || SiteDataMigration.HasOwnRecord(site.Folder))
            .ToList();
        // A folder whose first copy gave up is not planned again: that is the work the marker saves.
        foreach (var holder in holders.Where(h => !File.Exists(Path.Combine(h.Folder, GaveUpFileName))))
            if (IsFinished(settingsRoot, legacyRoot, dataRoot, holder.SiteCode, holder.FolderName, holder.Folder)) return null;

        if (holders.Count > 0)
        {
            var chosen = holders.FirstOrDefault(h => h.SiteCode == settingsCode);
            var holder = chosen.SiteCode is null ? holders[0] : chosen;
            return new Target(holder.SiteCode, holder.FolderName, SiteLegacyOrigin.ProviderOf(legacyRoot, holder.SiteCode));
        }

        var origin = SiteLegacyOrigin.Resolve(settingsRoot, legacyRoot, dataRoot, settingsCode, settings);
        if (origin.SiteCode is null)
        {
            try
            {
                SiteDataNotices.Add(dataRoot, "unknown-site",
                    $"Your earlier data was not copied into a ConfigMgr site, because the files do not show which site it belongs to. The earlier files are unchanged in {settingsRoot} and {legacyRoot}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return null;
        }
        // The site list can hold the code more than once (another provider). The files must show which one; a guess would mix two sites.
        // The provider of settings.json belongs to the site of settings.json; the history names the provider of its own site.
        var legacyProvider = origin.SiteCode == settingsCode && settings["ProviderMachine"] is JsonValue pv && pv.TryGetValue<string>(out var ps) ? ps : null;
        var (match, ambiguous) = Choose(origin.SiteCode, origin.Provider ?? legacyProvider, dataRoot);
        if (ambiguous)
        {
            try
            {
                SiteDataNotices.Add(dataRoot, "needs-answer:" + origin.SiteCode,
                    $"Your earlier data was not copied into ConfigMgr site {origin.SiteCode}, because the site list holds {origin.SiteCode} for more than one provider and the files do not show which one it belongs to. The earlier files are unchanged in {settingsRoot} and {legacyRoot}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return null;
        }
        return new Target(origin.SiteCode, match?.FolderName ?? origin.SiteCode, origin.Provider);
    }

    /// <summary>
    /// The folder for a code and a provider, by <see cref="SiteCatalog.Match"/>. Ambiguous is true when the code has more than one folder
    /// and none of them lists the provider, or no provider is named: the files then do not show which environment the data belongs to. A code with one folder takes it.
    /// </summary>
    private static (SiteInfo? Folder, bool Ambiguous) Choose(string siteCode, string? provider, string dataRoot)
    {
        var match = SiteCatalog.Match(siteCode, provider, dataRoot);
        // With no provider named, Match takes the first folder: with several folders that is a guess.
        var several = (match.Kind == SiteMatchKind.NeedsAnswer || string.IsNullOrWhiteSpace(provider))
            && SiteCatalog.List(dataRoot).Count(s => s.SiteCode == siteCode) > 1;
        return (match.Existing, several);
    }

    /// <summary>
    /// True when nothing is left to copy into a site folder that holds APD data. The stamp of APD shows it. Without the stamp, a dry run of
    /// the migration must find nothing to copy and no file in use: a marker that another app completed does not show that APD finished.
    /// A folder that passes the dry run gets the stamp.
    /// </summary>
    private static bool IsFinished(string settingsRoot, string legacyRoot, string dataRoot, string siteCode, string folderName, string siteFolder)
    {
        if (File.Exists(Path.Combine(siteFolder, SiteDataMigration.StampFileName)))
        {
            // The stamp ends the first copy. A marker that a crash or a failed delete left behind must not outlive it.
            DeleteFirstCopyMarker(siteFolder);
            return true;
        }
        var plan = SiteDataMigration.Plan(new SiteMigrationOptions
        {
            Root = settingsRoot,
            LegacyRoot = legacyRoot,
            DataRoot = dataRoot,
            TargetSite = siteCode,
            TargetFolder = folderName,
            Provider = SiteLegacyOrigin.ProviderOf(legacyRoot, siteCode),
        });
        if (plan.Outcome != "DryRun" || plan.Items.Any(i => i.Status is SiteMigrationStatus.Failed || i.Retry)) return false;
        // A shared settings file that another app wrote after APD merged it holds a record of that app in place of the record of APD.
        // Keys that the user removed since then are not missing data. A name that still has the spelling of the other app is not read by APD, so that row stays.
        var apdRan = SiteDataMigration.HasOwnRecord(siteFolder);
        if (plan.Items.Any(i => i.Status == SiteMigrationStatus.Planned
            && !(apdRan && i.Id is "settings" or "app-state" && !i.Detail.Contains(SiteDataMigration.RenamedMarker, StringComparison.Ordinal) && SiteDataMigration.HasOtherWritersRecord(siteFolder, i.Destination)))) return false;
        // What differs on both sides is told once, as after a run.
        var shown = new SiteMigrationReport(plan.DryRun, plan.SiteCode, plan.SiteFolder, plan.Outcome, plan.Reason,
            plan.Items.Where(i => !(apdRan && i.Id is "settings" or "app-state" && !i.Detail.Contains(SiteDataMigration.RenamedMarker, StringComparison.Ordinal) && SiteDataMigration.HasOtherWritersRecord(siteFolder, i.Destination))).ToList());
        try
        {
            ReportKept(dataRoot, new Target(siteCode, folderName, null), shown);
            SiteDataMigration.WriteStamp(siteFolder, siteCode, DateTime.UtcNow);
            DeleteFirstCopyMarker(siteFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return true;
    }

    /// <summary>Takes the lock of the data root. Waits up to <paramref name="wait"/>; null when another process still holds it.</summary>
    private static FileStream? AcquireLock(string dataRoot, TimeSpan wait)
    {
        var deadline = DateTime.UtcNow + wait;
        while (true)
        {
            try
            {
                Directory.CreateDirectory(dataRoot);
                return new FileStream(Path.Combine(dataRoot, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= deadline) return null;
                Thread.Sleep(100);
            }
        }
    }
}
