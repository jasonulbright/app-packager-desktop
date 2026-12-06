using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ApplicationPackagerEngine.Services;

/// <summary>What the start of the app decided about the site layout.</summary>
/// <param name="ActiveFolder">The active site folder name, or null when the single-site layout stays in use.</param>
/// <param name="Source">Where the choice came from: an environment variable name, active-site.json, "settings" or "none".</param>
/// <param name="Migration">The migration report of this start, or null when no migration ran.</param>
/// <param name="Notice">A text for the user about their data, or null. Data messages stay until <see cref="SiteStartup.AcknowledgeNotice"/>.</param>
public sealed record SiteStartupResult(string? ActiveFolder, string Source, SiteMigrationReport? Migration, string? Notice);

/// <summary>
/// The first step of the app, before any store is read. It runs the migration of the single-site data once
/// (copy, verify by SHA-256, keep the old files), chooses the active site and makes it the process site.
/// The order of choice is the contract's: SUITE_CM_SITECODE, APP_PACKAGER_SITE, active-site.json, then the site code of settings.json.
/// Other apps write migration.json into the same site folders, so a marker alone does not show that APD copied its data:
/// a site is finished when APD's own stamp exists or a completed marker holds an APD record.
/// A failed first migration leaves the single-site layout in use: the old files stay the live files.
/// </summary>
public static class SiteStartup
{
    public const string KeptListFileName = "apd-data-kept-both.txt";
    private const string LockFileName = "apd-migration.lock";

    /// <summary>The result of the latest <see cref="Initialize"/> in this process, for the notice that the window shows.</summary>
    public static SiteStartupResult? Last { get; private set; }

    private static string? _lastDataRoot;

    public static SiteStartupResult Initialize(string? settingsRoot = null, string? legacyRoot = null, string? dataRoot = null, Func<string, string?>? getEnvironmentVariable = null)
    {
        dataRoot ??= SiteDataPaths.DataRoot;
        var result = InitializeCore(settingsRoot ?? AppDataPaths.Root, legacyRoot ?? AppDataPaths.LegacyRoot, dataRoot,
            getEnvironmentVariable ?? Environment.GetEnvironmentVariable);
        _lastDataRoot = dataRoot;
        Last = result;
        return result;
    }

    /// <summary>The user saw the notice of the latest start: its data messages are not shown again.</summary>
    public static void AcknowledgeNotice(string? dataRoot = null)
    {
        if ((dataRoot ?? _lastDataRoot) is not { } root) return;
        try { SiteDataNotices.Acknowledge(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static SiteStartupResult InitializeCore(string settingsRoot, string legacyRoot, string dataRoot, Func<string, string?> getEnvironmentVariable)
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
            migration = Migrate(settingsRoot, legacyRoot, dataRoot, legacyCode!.ToUpperInvariant(), settings!);
        if (migration.KeepSingleSite)
        {
            SiteContext.Deactivate();
            return new SiteStartupResult(null, "none", migration.Report, Notice(dataRoot, migration));
        }

        // 2. The active site.
        var active = SiteDataPaths.GetActiveSite(dataRoot, getEnvironmentVariable);
        string? folder = null;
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
            var name = legacyCode!.ToUpperInvariant();
            if (Directory.Exists(SiteDataPaths.GetSiteFolder(name, dataRoot: dataRoot)))
            {
                folder = name;
                source = "settings";
            }
        }
        if (folder is null)
        {
            SiteContext.Deactivate();
            return new SiteStartupResult(null, "none", migration.Report, Notice(dataRoot, migration));
        }

        SiteContext.Activate(folder, dataRoot);
        if (source == "settings")
        {
            // Tools that start directly read active-site.json; the first start writes it.
            try { SiteCatalog.WriteActiveSite(folder, dataRoot); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            // The provider of the single site is listed in site.json when the migration wrote it without one.
            if (!string.IsNullOrWhiteSpace(legacyProvider))
            {
                try { SiteCatalog.AddProvider(folder, legacyProvider!, dataRoot); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        return new SiteStartupResult(folder, source, migration.Report, Notice(dataRoot, migration));
    }

    /// <summary>The outcome of the migration step. Message is a text for this start only.</summary>
    private sealed record Migration(SiteMigrationReport? Report = null, string? Message = null, bool KeepSingleSite = false);

    private sealed record Target(string SiteCode, string? Provider, bool HistoryOnly);

    private static string? Notice(string dataRoot, Migration migration)
    {
        var texts = new List<string>();
        if (migration.Message is not null) texts.Add(migration.Message);
        texts.AddRange(SiteDataNotices.Pending(dataRoot));
        return texts.Count == 0 ? null : string.Join("\n\n", texts);
    }

    private static Migration Migrate(string settingsRoot, string legacyRoot, string dataRoot, string settingsCode, JsonObject settings)
    {
        if (Decide(settingsRoot, legacyRoot, dataRoot, settingsCode, settings) is null) return new Migration();
        // Two processes that start at once must not copy at the same time. The second one decides again after the first.
        using var held = AcquireLock(dataRoot);
        if (held is null || Decide(settingsRoot, legacyRoot, dataRoot, settingsCode, settings) is not { } target) return new Migration();

        var siteFolder = SiteDataPaths.GetSiteFolder(target.SiteCode, dataRoot: dataRoot);
        var usedBefore = File.Exists(Path.Combine(siteFolder, SiteContext.Areas.Results, SiteHistoryDatabase.FileName));
        var report = SiteDataMigration.Run(new SiteMigrationOptions
        {
            Root = settingsRoot,
            LegacyRoot = legacyRoot,
            DataRoot = dataRoot,
            TargetSite = target.SiteCode,
            Provider = target.Provider,
            HistoryOnly = target.HistoryOnly,
        });

        if (report.Outcome == "Failed")
        {
            var detail = report.Items.FirstOrDefault(i => i.Status == SiteMigrationStatus.Failed)?.Detail;
            // A site that the app already used stays in use, so the work done in it stays visible.
            return usedBefore
                ? new Migration(report, $"The earlier data for ConfigMgr site {target.SiteCode} could not be copied. Nothing was deleted. App Packager Desktop tries again at the next start. {detail}")
                : new Migration(report, "The data for the site could not be copied into the per-site layout. The earlier data stays in use and nothing was changed. " + detail, KeepSingleSite: true);
        }

        var copied = report.Items.Any(i => i.Status == SiteMigrationStatus.Copied);
        string? message = null;
        if (!target.HistoryOnly)
        {
            ReportKept(settingsRoot, dataRoot, target.SiteCode, report);
            if (report.Items.Any(i => i.Retry))
                message = "Some data was not copied into the per-site layout because a file is in use. Both copies are kept. App Packager Desktop tries again at the next start.";
        }
        if (copied && usedBefore)
        {
            var backup = report.BackupFolder is null ? "" : $" The site files from before this copy are in {report.BackupFolder}.";
            SiteDataNotices.Add(dataRoot, "restored:" + target.SiteCode,
                $"App Packager Desktop copied earlier data into ConfigMgr site {target.SiteCode}. This data was not copied before.{backup}");
        }
        if (copied && target.SiteCode != settingsCode)
            SiteDataNotices.Add(dataRoot, "moved:" + target.SiteCode,
                $"Your earlier data belongs to ConfigMgr site {target.SiteCode} and was copied to that site. Select {target.SiteCode} in the site list to see it.");
        if (target.Provider is { Length: > 0 } provider && copied)
        {
            try { SiteCatalog.AddProvider(target.SiteCode, provider, dataRoot); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new Migration(report, message);
    }

    /// <summary>Writes the list of what differs on both sides, and a message that names the list. A list that did not change is not reported again.</summary>
    private static void ReportKept(string settingsRoot, string dataRoot, string siteCode, SiteMigrationReport report)
    {
        var kept = report.Items.Where(i => i.Status == SiteMigrationStatus.Conflict || (i.Status == SiteMigrationStatus.Blocked && !i.Retry)).ToList();
        if (kept.Count == 0) return;
        var text = new StringBuilder($"Data that was not copied into ConfigMgr site {siteCode}. Nothing was deleted.\r\n");
        var identity = new StringBuilder(siteCode);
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
        var list = Path.Combine(SiteDataPaths.GetSiteFolder(siteCode, dataRoot: dataRoot), KeptListFileName);
        try { File.WriteAllText(list, text.ToString(), new UTF8Encoding(false)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var id = "kept:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString())));
        SiteDataNotices.Add(dataRoot, id,
            $"Some data was not copied into the per-site layout because a file differs or is in use. Both copies are kept. The list is in {list}.");
    }

    /// <summary>The site that needs a migration now, or null. Writes only a missing stamp and the message about an unknown site.</summary>
    private static Target? Decide(string settingsRoot, string legacyRoot, string dataRoot, string settingsCode, JsonObject settings)
    {
        var history = Path.Combine(legacyRoot, SiteHistoryDatabase.FileName);
        // The single-site data goes to one site only. A site that APD copied into keeps it, whatever settings.json names now:
        // that code mirrors the last selection.
        var holders = SiteCatalog.List(dataRoot)
            .Where(site => site.FolderName == site.SiteCode)
            .Select(site => (site.SiteCode, Folder: SiteDataPaths.GetSiteFolder(site.FolderName, dataRoot: dataRoot)))
            .Where(site => File.Exists(Path.Combine(site.Folder, SiteDataMigration.StampFileName)) || SiteDataMigration.HasOwnRecord(site.Folder))
            .ToList();
        var finished = false;
        foreach (var holder in holders) finished |= IsFinished(holder.Folder, holder.SiteCode, history);
        if (finished) return null;

        if (holders.Count > 0)
        {
            var folder = holders.FirstOrDefault(h => h.SiteCode == settingsCode);
            var holder = folder.SiteCode is null ? holders[0] : folder;
            var historyOnly = SiteDataMigration.HasCompletedMarker(holder.Folder);
            return new Target(holder.SiteCode, SiteLegacyOrigin.ProviderOf(legacyRoot, holder.SiteCode), historyOnly);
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
        return new Target(origin.SiteCode, origin.Provider, false);
    }

    /// <summary>
    /// True when nothing is left to copy into a site that holds APD data. A completed marker without the stamp gets the stamp,
    /// unless the earlier history.db has no APD record: then another app completed a migration that APD had not finished.
    /// </summary>
    private static bool IsFinished(string siteFolder, string siteCode, string earlierHistory)
    {
        if (File.Exists(Path.Combine(siteFolder, SiteDataMigration.StampFileName))) return true;
        if (!SiteDataMigration.HasCompletedMarker(siteFolder)) return false;
        if (File.Exists(earlierHistory) && !SiteDataMigration.HasHistoryRecord(siteFolder)) return false;
        try { SiteDataMigration.WriteStamp(siteFolder, siteCode, DateTime.UtcNow); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return true;
    }

    private static FileStream? AcquireLock(string dataRoot)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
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
