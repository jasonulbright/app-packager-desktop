using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerUI.Models;

namespace ApplicationPackagerUI.Services;

public class SettingsService : IRunSettingsReader<AppSettings>
{
    public const string LauncherSiteCodeVariable = "SUITE_CM_SITECODE";
    public const string LauncherProviderVariable = "SUITE_CM_PROVIDER";

    private static string SettingsDir => AppDataPaths.Root;

    public static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _gate = new();

    // Launcher values applied in memory by Load. Each holds the value applied and the
    // value it replaced; a save that is not an operator edit writes the replaced value.
    private (string Applied, string Original)? _launcherSite;
    private (string Applied, string Original)? _launcherProvider;

    private Action<AppSettings>? _runOverrides;

    /// <summary>
    /// Values every later Load applies over the stored settings, for this instance only.
    /// An instance with run overrides refuses to write: a save would persist values the
    /// operator never saved.
    /// </summary>
    public void ApplyRunOverrides(Action<AppSettings> overrides) => _runOverrides = overrides;

    /// <summary>
    /// The longest a load waits for settings.json while another writer's replace side file
    /// shows the name is only briefly absent, or while the file is held without read sharing.
    /// </summary>
    public static readonly TimeSpan MissingFileWait = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan MissingFileQuietPeriod = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// A seam for tests: called with the number of the attempt (1, 2, 3 ...) at the start of every attempt to read settings.json, on the
    /// thread of the load. A test makes the file appear at a chosen attempt, so a load that waits for it never depends on a clock.
    /// Null in the program.
    /// </summary>
    public static Action<int>? ReadAttemptHook { get; set; }

    private bool? _fileAtStart;

    /// <summary>
    /// True when a settings file existed before this instance first read or wrote one. A setup that the operator did not finish leaves a
    /// file, so a later start is not a new install.
    /// </summary>
    public bool FileExistedAtStart
    {
        get { lock (_gate) return _fileAtStart ?? File.Exists(SettingsPath); }
    }

    private bool _readOnce;
    private (bool Read, string? Text, string? Error) _onceRead;

    /// <summary>
    /// Reads settings.json at the first Load and serves that read to every later Load of
    /// this instance, so one command-line run uses one set of values even when another
    /// process saves the file during the run. Each Load still returns a new object.
    /// </summary>
    public void ReadFileOncePerRun()
    {
        lock (_gate) _readOnce = true;
    }

    /// <summary>
    /// The files that make the settings text, as they were when it was read: the global file and, with a site active, the two site files. A file
    /// that changed since has another last-write time or length.
    /// </summary>
    private sealed record FileStamp(string Global, long GlobalTicks, long GlobalLength, string SitePath, long SiteTicks, long SiteLength,
        string StatePath, long StateTicks, long StateLength, string? ActiveFolder);

    /// <summary>
    /// A file written within this time is not trusted to show a change by its last-write time: a second write in the same clock tick keeps the
    /// time. Its text is read again, so a cache never serves an older text of a file that is still changing.
    /// </summary>
    private static readonly TimeSpan RecentWrite = TimeSpan.FromSeconds(2);

    private (FileStamp Stamp, string Json)? _textCache;

    /// <summary>The stamp of the files now, or null when the text must be read: a file is missing, was written a moment ago, or cannot be examined.</summary>
    private static FileStamp? CaptureStamp()
    {
        try
        {
            var limit = DateTime.UtcNow - RecentWrite;
            bool Settled(FileInfo file) => file.Exists && file.LastWriteTimeUtc < limit;
            var global = new FileInfo(SettingsPath);
            if (!Settled(global)) return null;
            if (SiteContext.ActiveSiteFolder is not { } siteFolder)
                return new FileStamp(global.FullName, global.LastWriteTimeUtc.Ticks, global.Length, "", 0, 0, "", 0, 0, null);
            var site = new FileInfo(SiteSettingsSplit.SettingsPathOf(siteFolder));
            var state = new FileInfo(SiteSettingsSplit.AppStatePathOf(siteFolder));
            if (!Settled(site) || !Settled(state)) return null;
            return new FileStamp(global.FullName, global.LastWriteTimeUtc.Ticks, global.Length, site.FullName, site.LastWriteTimeUtc.Ticks, site.Length,
                state.FullName, state.LastWriteTimeUtc.Ticks, state.Length, SiteContext.ActiveFolderName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public AppSettings Load()
    {
        bool readOnce;
        (bool Read, string? Text, string? Error) cached;
        lock (_gate) (readOnce, cached) = (_readOnce, _onceRead);
        // Settings text that no file has changed since is served again. This skips the read of the three files and the parse of the site overlay.
        var stamp = cached.Read || readOnce ? null : CaptureStamp();
        string? json = null;
        string? readError = null;
        string? siteProblem = null;
        var textCached = false;
        if (stamp is not null)
            lock (_gate)
                if (_textCache is { } hit && hit.Stamp == stamp) (json, textCached) = (hit.Json, true);
        if (!textCached) (json, readError) = cached.Read ? (cached.Text, cached.Error) : ReadSettingsText();
        lock (_gate) _fileAtStart ??= json is not null || readError is not null;
        if (readOnce && !cached.Read)
        {
            lock (_gate)
            {
                if (_onceRead.Read) (json, readError) = (_onceRead.Text, _onceRead.Error);
                else _onceRead = (true, json, readError);
            }
        }

        // With a site active the site-scoped values come from the site files only; the global file's copies are ignored.
        if (!textCached)
        {
            if (readError is null && json is not null)
            {
                json = SettleSpelling(OverlayActiveSite(json, out siteProblem));
                // Keep the text only when no file changed during the read and no problem was found.
                if (stamp is not null && siteProblem is null && CaptureStamp() == stamp)
                    lock (_gate) _textCache = (stamp, json);
            }
            else if (readError is null) siteProblem = MissingGlobalProblem();
        }

        AppSettings settings;
        var unreadable = false;
        if (readError is null && json is null)
        {
            settings = new AppSettings { FirstRunCompleted = false, SiteCodeSaved = false, Systems = new SystemsInUse(), StagingRootMigrated = true };
        }
        else
        {
            try
            {
                if (readError is not null) throw new IOException(readError);
                settings = JsonSerializer.Deserialize<AppSettings>(json!, JsonOptions) ?? new AppSettings();
                // Settings written before the Intune target existed carry no section, or a section
                // with no target; the property default, ConfigMgr, applies to a missing value.
                settings.Intune ??= new IntuneSettings();
                if (!string.IsNullOrWhiteSpace(settings.Intune.Cloud)
                    && !ApplicationPackagerEngine.Services.IntuneCloudEnvironment.IsSupported(settings.Intune.Cloud))
                    QueueCloudWarning(settings.Intune.Cloud);
                settings.Intune.Cloud = ApplicationPackagerEngine.Services.IntuneCloudEnvironment.Normalize(settings.Intune.Cloud);
                settings.FirstRunCompleted = FirstRunDecision.ResolveCompleted(settings.FirstRunCompleted, settingsFileExisted: true);
                if (settings.CitrixSwitches is null && settings.Cwa is not null)
                    settings.CitrixSwitches = settings.Cwa.ToSwitches();
                settings.Cwa = null;
                settings.LocalSourceFolders ??= [];
                settings.SideFiles ??= [];
                settings.ScriptSigning = ApplicationPackagerEngine.Models.Signing.SigningPolicy.FromSettings(settings.ScriptSigning);
                var systemsStored = settings.Systems is not null;
                settings.Systems = SystemsInUse.Resolve(settings.Systems, settings.Intune.TenantId, settings.Wsus?.ServerName);
                settings.Wsus = WsusSettings.FromStored(settings.Wsus);
                settings.OneClick ??= new OneClickSettings();
                settings.OneClick.Destinations = (settings.OneClick.Destinations ?? [])
                    .Where(kv => kv.Value is not null)
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
                settings.OneClick.OnExisting = ApplicationPackagerEngine.Services.OneClick.OneClickOnExisting.Normalize(settings.OneClick.OnExisting);
                ResolveStoredTarget(settings, systemsStored);
                DiscoveryPreferences.Normalize(settings);
                settings.AppStates ??= [];
                settings.CommandOverrides ??= [];
                // Apps is the container of the PowerShell app, not an application. A file in the single-site layout can hold it too.
                settings.DistributionOverrides = (settings.DistributionOverrides ?? [])
                    .Where(kv => kv.Value is not null && !string.Equals(kv.Key, SiteSettingsSplit.PowerShellContainer, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(kv => kv.Key, kv => kv.Value);
                if (RemovedDefinitionSettings.Apply(settings) is { } removedNotice)
                    lock (_gate)
                    {
                        if (_pendingWarning is null) _pendingWarning = removedNotice;
                        else if (!_pendingWarning.Contains(removedNotice, StringComparison.Ordinal)) _pendingWarning += " " + removedNotice;
                    }
                foreach (var state in settings.AppStates.Values.Where(s => s is not null))
                {
                    state.Published ??= [];
                    state.NotSupported ??= [];
                }
                // A file written before the flag existed saved its site code with every save.
                settings.SiteCodeSaved ??= JsonNode.Parse(json!) is JsonObject root && root.ContainsKey(nameof(AppSettings.SiteCode));
                MigrateLegacyStagingRoot(settings);
            }
            catch (Exception ex)
            {
                MarkUnreadable(ex.Message);
                unreadable = true;
                settings = new AppSettings { FirstRunCompleted = false, SiteCodeSaved = false, Systems = new SystemsInUse(), StagingRootMigrated = true, ReadProblem = ex.Message };
            }
        }

        if (!unreadable)
            lock (_gate) _unreadableReason = null;
        // A damaged or locked site file is never replaced by defaults: no automatic save writes until the operator saves (the unreadable file is kept first).
        if (siteProblem is not null)
        {
            MarkUnreadable(siteProblem);
            settings.ReadProblem = siteProblem;
        }
        ApplyLauncherDefaults(settings);
        _runOverrides?.Invoke(settings);
        return settings;
    }

    /// <summary>
    /// Reads a spelling of the PowerShell app for a name of this app (DPGroupName for DpGroupName). When both are present and differ, the
    /// value of this app is used and the other value goes to the list of the site (<see cref="SiteSettingsSpelling"/>).
    /// </summary>
    private static string SettleSpelling(string json)
    {
        try
        {
            if (JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is not JsonObject root) return json;
            var differences = SiteSettingsSpelling.Normalize(root);
            if (differences.Count > 0 && SiteContext.ActiveSiteFolder is { } folder && SiteContext.ActiveFolderName is { } name)
                SiteSettingsSpelling.Report(folder, name, differences);
            return root.ToJsonString(JsonOptions);
        }
        catch (JsonException)
        {
            return json;
        }
    }

    /// <summary>The site settings file of the active site, or null when the single-site layout is in use.</summary>
    public static string? SiteSettingsPath => SiteContext.ActiveSiteFolder is { } f ? SiteSettingsSplit.SettingsPathOf(f) : null;

    /// <summary>The per-application site state file of the active site, or null when the single-site layout is in use.</summary>
    public static string? SiteAppStatePath => SiteContext.ActiveSiteFolder is { } f ? SiteSettingsSplit.AppStatePathOf(f) : null;

    /// <summary>
    /// With a site active and no global settings.json: the reason the site settings cannot be used, or null. A site file that holds another
    /// site database account needs the global file (the stored password is there), and a site file that cannot be read is no site file.
    /// A new user with no site file and no global file has no problem.
    /// </summary>
    private static string? MissingGlobalProblem()
    {
        if (SiteContext.ActiveSiteFolder is not { } siteFolder) return null;
        var path = SiteSettingsSplit.SettingsPathOf(siteFolder);
        var site = SiteSettingsSplit.ReadObject(path);
        if (site is null) return File.Exists(path) ? $"site file {path} is damaged or locked" : null;
        return NamesAnotherAccount(site)
            ? $"{SettingsPath} is missing, and the site settings name another site database account"
            : null;
    }

    /// <summary>True when a site settings text names a site database account other than the signed-in account (an unknown kind counts).</summary>
    private static bool NamesAnotherAccount(JsonObject site)
    {
        var account = site["SiteDatabaseSignIn"] is JsonObject signIn && signIn["Account"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        return SiteDatabaseAccounts.Parse(account) is not SiteDatabaseAccountKind.SignedInAccount;
    }

    /// <summary>
    /// The side files of the site settings file that a writer left (the new text, the old text) and the copies of an unreadable file:
    /// the only place that can still show which account the site had when its file is absent.
    /// </summary>
    private static IEnumerable<string> SiteSideFiles(string path)
    {
        var folder = Path.GetDirectoryName(path);
        if (folder is null || !Directory.Exists(folder)) yield break;
        var name = Path.GetFileName(path);
        IEnumerable<string> found;
        try { found = Directory.EnumerateFiles(folder, name + ".*").ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var file in found)
            if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                || file.Contains(".unreadable-", StringComparison.OrdinalIgnoreCase))
                yield return file;
    }

    /// <summary>True when a side file of the absent site settings file shows another site database account.</summary>
    private static bool SideFilesNameAnotherAccount(string path)
    {
        foreach (var file in SiteSideFiles(path))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is JsonObject side
                    && NamesAnotherAccount(side)) return true;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return false;
    }

    /// <summary>
    /// Waits for a site settings file that is absent while a side file of a replace shows, up to <see cref="MissingFileWait"/>. It never waits
    /// for a file that is absent with no side file. The file as read, or null.
    /// </summary>
    private static JsonObject? WaitForSiteFile(string path)
    {
        var deadline = DateTime.UtcNow + MissingFileWait;
        while (true)
        {
            var read = SiteSettingsSplit.ReadObject(path);
            if (read is not null || File.Exists(path)) return read;
            if (DateTime.UtcNow >= deadline || !SideFilePresent(path)) return null;
            Thread.Sleep(10);
        }
    }

    /// <summary>
    /// True while a side file of a replace of <paramref name="path"/> shows. A side file that is older than a few seconds is a leftover of a
    /// writer that did not end, not a replace in progress, so it does not make a load wait.
    /// </summary>
    private static bool SideFilePresent(string path)
    {
        try
        {
            var limit = DateTime.UtcNow - TimeSpan.FromSeconds(10);
            return SiteSideFiles(path).Any(f => !f.Contains(".unreadable-", StringComparison.OrdinalIgnoreCase) && File.GetLastWriteTimeUtc(f) >= limit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True when the global settings text holds a protected site database password under the key of the site folder.</summary>
    private static bool HasStoredPasswordFor(string globalJson, string folderName)
    {
        try
        {
            return JsonNode.Parse(globalJson, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is JsonObject global
                && global["SiteDatabasePasswordsProtected"] is JsonObject passwords
                && passwords[folderName] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// True when the site folder holds a file besides site.json (and its side files) and the side files of the site settings file: the
    /// site was used before. A folder that a site was just created in holds site.json only.
    /// </summary>
    private static bool SiteFolderHoldsContent(string siteFolder)
    {
        try
        {
            if (!Directory.Exists(siteFolder)) return false;
            return Directory.EnumerateFiles(siteFolder, "*", SearchOption.AllDirectories).Any(f =>
            {
                var name = Path.GetFileName(f);
                return !name.StartsWith("site.json", StringComparison.OrdinalIgnoreCase)
                    && !name.StartsWith(SiteSettingsSplit.SettingsFileName + ".", StringComparison.OrdinalIgnoreCase);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string OverlayActiveSite(string globalJson, out string? problem)
    {
        problem = null;
        if (SiteContext.ActiveFolderName is not { } folderName || SiteContext.ActiveSiteFolder is not { } siteFolder) return globalJson;
        // Each site file is read once, so a file that locks or breaks between a check and a read cannot pass the check and give no values.
        var files = new[] { SiteSettingsSplit.SettingsPathOf(siteFolder), SiteSettingsSplit.AppStatePathOf(siteFolder) };
        var read = new JsonObject?[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            read[i] = SiteSettingsSplit.ReadObject(files[i]);
            if (i == 0 && read[i] is null && !File.Exists(files[i]))
            {
                // A writer that replaces the file through a side file leaves the name absent for a moment: wait while a side file shows.
                // A file that is absent with no side file is a new site (or a site that was added again), not a problem. A file that
                // stays absent while a side file or a copy shows another account is one: the signed-in account is not used instead.
                if (SideFilePresent(files[i])) read[i] = WaitForSiteFile(files[i]);
                // A password stored for this site folder is evidence too: a site that was used (its folder holds files besides
                // site.json) and lost its settings file may have had another account. A site with an empty folder is new, or was added again.
                if (read[i] is null && !File.Exists(files[i])
                    && (SideFilesNameAnotherAccount(files[i]) || (HasStoredPasswordFor(globalJson, folderName) && SiteFolderHoldsContent(siteFolder))))
                {
                    problem = $"site file {files[i]} is missing";
                    return globalJson;
                }
            }
            if (read[i] is null && File.Exists(files[i])) { problem = $"site file {files[i]} is damaged or locked"; return globalJson; }
        }
        try
        {
            if (JsonNode.Parse(globalJson, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is not JsonObject global) return globalJson;
            SiteDataPaths.TryParseFolderName(folderName, out var parsed);
            var info = SiteCatalog.Get(folderName);
            var overlaid = SiteSettingsSplit.Overlay(global, read[0], read[1], parsed!.SiteCode, info?.DefaultProvider);
            // A site file that holds the key SiteCodeSaved is not read; the flag is global. A site that exists is a saved site.
            overlaid["SiteCodeSaved"] = true;
            return overlaid.ToJsonString(JsonOptions);
        }
        catch (JsonException)
        {
            return globalJson;
        }
    }

    /// <summary>
    /// The text of settings.json; null text and null error when there is no file. A writer
    /// that replaces the file through a side file can leave the name absent for a moment,
    /// and a writer or reader without read sharing holds it for a moment: both are retried
    /// up to <see cref="MissingFileWait"/>. A missing file with no visible side file must
    /// stay absent for a short quiet period before it is treated as a first run; a replace
    /// can briefly hide both names while the filesystem completes the rename.
    /// </summary>
    private static (string? Text, string? Error) ReadSettingsText()
    {
        var deadline = DateTime.UtcNow + MissingFileWait;
        var missingQuietDeadline = DateTime.UtcNow + MissingFileQuietPeriod;
        var attempt = 0;
        while (true)
        {
            ReadAttemptHook?.Invoke(++attempt);
            try
            {
                return (File.ReadAllText(SettingsPath), null);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                var now = DateTime.UtcNow;
                if (now >= deadline) return (null, null);
                if (ReplaceSideFilePresent()) missingQuietDeadline = now + MissingFileQuietPeriod;
                else if (now >= missingQuietDeadline) return (null, null);
            }
            catch (IOException ex) when (FileRetry.IsSharingViolation(ex))
            {
                if (DateTime.UtcNow >= deadline) return (null, ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (null, ex.Message);
            }
            Thread.Sleep(10);
        }
    }

    private static bool ReplaceSideFilePresent()
    {
        try
        {
            var name = Path.GetFileName(SettingsPath);
            return Directory.Exists(SettingsDir)
                   && Directory.EnumerateFiles(SettingsDir, name + ".*")
                       .Any(f => f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Set while the file on disk failed to load: an automatic save would replace the
    // operator's One Click history and refusal memory with defaults.
    private string? _unreadableReason;
    private string? _pendingWarning;
    private bool _warned;
    private bool _intuneCloudWarningGiven;

    private void QueueCloudWarning(string cloud)
    {
        lock (_gate)
        {
            if (_intuneCloudWarningGiven) return;
            _intuneCloudWarningGiven = true;
            var notice = $"The cloud '{cloud}' in the settings file is not valid. The app uses Commercial. Use one of: Commercial, USGov, USGovDoD.";
            if (_pendingWarning is null) _pendingWarning = notice;
            else if (!_pendingWarning.Contains(notice, StringComparison.Ordinal)) _pendingWarning += " " + notice;
        }
    }

    /// <summary>True while the settings file on disk failed to load; no automatic save writes it.</summary>
    public bool IsFileUnreadable
    {
        get { lock (_gate) return _unreadableReason is not null; }
    }

    private void MarkUnreadable(string reason)
    {
        lock (_gate)
        {
            _unreadableReason = reason;
            if (_warned) return;
            _warned = true;
            _pendingWarning = $"Settings file could not be read: {SettingsPath} ({reason}). Defaults are in use and nothing is written to that file " +
                              "until Settings is saved; that save first keeps the unreadable file as " + Path.GetFileName(SettingsPath) + ".unreadable-<timestamp>.";
        }
    }

    private bool _stagingNoticeGiven;

    /// <summary>
    /// Moves a DownloadRoot still at the staging default of earlier versions to the
    /// per-user staging folder, once per settings file. A root the operator sets after
    /// the flag is stored is kept as it is.
    /// </summary>
    private void MigrateLegacyStagingRoot(AppSettings settings)
    {
        if (settings.StagingRootMigrated == true) return;
        settings.StagingRootMigrated = true;
        if (!AppDataPaths.IsLegacyStagingRoot(settings.DownloadRoot)) return;

        settings.DownloadRoot = AppDataPaths.DefaultStagingRoot;
        lock (_gate)
        {
            if (_stagingNoticeGiven) return;
            _stagingNoticeGiven = true;
            _pendingWarning = $"The staging folder changed from {AppDataPaths.LegacyStagingRoot} to {settings.DownloadRoot}: other accounts can write under the old folder. " +
                              "Content staged earlier stays in the old folder; stage again before the next publish.";
            StoreStagingRootMove(settings.DownloadRoot);
        }
    }

    /// <summary>
    /// Writes the moved root and its flag into the stored file, leaving every other stored
    /// value as it is. A run with overrides never saves, so without this write each such
    /// run repeats the move and its notice.
    /// </summary>
    private static void StoreStagingRootMove(string downloadRoot)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(SettingsPath)) is not JsonObject stored) return;
            stored[nameof(AppSettings.DownloadRoot)] = downloadRoot;
            stored[nameof(AppSettings.StagingRootMigrated)] = true;
            ApplicationPackagerEngine.Services.Workbench.WorkbenchJson.WriteText(SettingsPath, stored.ToJsonString(JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
    }

    /// <summary>
    /// Reads the stored deployment target. A known name stays (an earlier MECM spelling maps to its ConfigMgr name). An empty value
    /// takes the name of the saved One Click default destinations when they exist, else the default of the setting, ConfigMgr, with a
    /// notice. An unknown value is kept as it is, so it reads as no destination and never as ConfigMgr, and the notice names the valid names.
    /// </summary>
    private void ResolveStoredTarget(AppSettings settings, bool systemsStored)
    {
        var stored = settings.Intune.DeploymentTarget;
        if (DeploymentTargets.IsKnown(stored))
        {
            settings.Intune.DeploymentTarget = DeploymentTargets.Normalize(stored);
            return;
        }
        // An empty target takes the combination of the Systems in Use check boxes that the file stores.
        if (string.IsNullOrWhiteSpace(stored) && systemsStored && settings.Systems is { } checkBoxes)
        {
            settings.Intune.DeploymentTarget = checkBoxes.ToTargetName();
            return;
        }

        string notice;
        if (string.IsNullOrWhiteSpace(stored))
        {
            if (settings.OneClick.DefaultDestinations is { } saved)
            {
                settings.Intune.DeploymentTarget = saved.ToTargetName();
                return;
            }
            settings.Intune.DeploymentTarget = DeploymentTargets.Mecm;
            notice = $"The Deployment Target in the settings file is empty. The app uses the default of that setting, {DeploymentTargets.Mecm}, until you select destinations in Settings, One Click.";
        }
        else
        {
            notice = $"The Deployment Target '{stored}' in the settings file is not valid, so the app publishes to no destination. Valid names: {DeploymentTargets.NamesText}. Select destinations in Settings, One Click.";
        }
        lock (_gate)
        {
            if (_pendingWarning is null) _pendingWarning = notice;
            else if (!_pendingWarning.Contains(notice, StringComparison.Ordinal)) _pendingWarning += " " + notice;
        }
    }

    /// <summary>The unreadable-file or staging-folder notice, once per process; null when there is none or it was taken.</summary>
    public string? TakeLoadWarning()
    {
        lock (_gate)
        {
            var warning = _pendingWarning;
            _pendingWarning = null;
            return warning;
        }
    }

    /// <summary>
    /// Fills an empty provider and a site code the operator never saved from the
    /// suite launcher's variables. The values live in memory only until an operator save.
    /// </summary>
    private void ApplyLauncherDefaults(AppSettings settings)
    {
        lock (_gate)
        {
            _launcherSite = null;
            _launcherProvider = null;
            var site = Environment.GetEnvironmentVariable(LauncherSiteCodeVariable)?.Trim();
            var provider = Environment.GetEnvironmentVariable(LauncherProviderVariable)?.Trim();
            if (!string.IsNullOrEmpty(site) && (settings.SiteCodeSaved != true || string.IsNullOrWhiteSpace(settings.SiteCode)))
            {
                _launcherSite = (site, settings.SiteCode);
                settings.SiteCode = site;
            }
            if (!string.IsNullOrEmpty(provider) && string.IsNullOrWhiteSpace(settings.ProviderMachine))
            {
                _launcherProvider = (provider, settings.ProviderMachine);
                settings.ProviderMachine = provider;
            }
        }
    }

    /// <summary>
    /// Writes the settings. A launcher-supplied site code or provider still unchanged is
    /// written as the value it replaced, so only an operator save persists it.
    /// </summary>
    public void Save(AppSettings settings) => Write(settings, operatorEdit: false);

    /// <summary>Writes the settings as the operator edited them, launcher values included.</summary>
    public void SaveOperatorEdit(AppSettings settings)
    {
        settings.SiteCodeSaved = true;
        Write(settings, operatorEdit: true);
        // The first save of a site code (Setup) starts the per-site layout: copy the single-site data, make the site active,
        // and write the settings again so the site keys go to the site files.
        if (!SiteContext.IsActive && _runOverrides is null && SiteDataPaths.IsValidSiteCode(settings.SiteCode))
        {
            // This runs on the UI thread: the wait for another process is short. A busy lock gives a notice, and the next start copies.
            var started = SiteStartup.Initialize(lockWait: TimeSpan.FromMilliseconds(500), countStarts: false);
            if (started.Notice is not null) lock (_gate) _pendingWarning = started.Notice;
            if (SiteContext.IsActive) Write(settings, operatorEdit: true);
        }
        OperatorSaved?.Invoke(settings);
    }

    /// <summary>Raised after the operator saved the settings (Options, the Setup window), with what was saved. The footer of the main window follows it.</summary>
    public event Action<AppSettings>? OperatorSaved;

    /// <summary>
    /// Replaces the file atomically. While the file on disk failed to load, an automatic
    /// save writes nothing; an operator save first copies the unreadable file to
    /// settings.json.unreadable-&lt;timestamp&gt;, then replaces it.
    /// </summary>
    private void Write(AppSettings settings, bool operatorEdit)
    {
        if (_runOverrides is not null)
            throw new InvalidOperationException("These settings carry run overrides for this process and are not written.");
        lock (_gate) _fileAtStart ??= File.Exists(SettingsPath);
        Directory.CreateDirectory(SettingsDir);
        var node = JsonSerializer.SerializeToNode(settings, JsonOptions)!.AsObject();
        lock (_gate)
        {
            if (_unreadableReason is not null)
            {
                if (!operatorEdit) return;
                if (File.Exists(SettingsPath)) PreserveUnreadable();
                _unreadableReason = null;
            }
            if (operatorEdit)
            {
                _launcherSite = null;
                _launcherProvider = null;
            }
            else
            {
                if (_launcherSite is { } site && settings.SiteCodeSaved != true && settings.SiteCode == site.Applied)
                    node[nameof(AppSettings.SiteCode)] = site.Original;
                if (_launcherProvider is { } provider && settings.ProviderMachine == provider.Applied)
                    node[nameof(AppSettings.ProviderMachine)] = provider.Original;
            }
            if (SiteContext.ActiveSiteFolder is { } siteFolder && SiteContext.ActiveFolderName is { } folderName)
            {
                WriteSplit(node, siteFolder, folderName);
                return;
            }
            ApplicationPackagerEngine.Services.Workbench.WorkbenchJson.WriteText(SettingsPath, node.ToJsonString(JsonOptions));
        }
    }

    /// <summary>
    /// The save of an active site: the site keys go to the site files, everything else to the global file. The site code is the
    /// code of the active folder; a switch of site is the only way to change it, so a save can never write into another site.
    /// </summary>
    private void WriteSplit(JsonObject node, string siteFolder, string folderName)
    {
        SiteDataPaths.TryParseFolderName(folderName, out var parsed);
        node[nameof(AppSettings.SiteCode)] = parsed!.SiteCode;
        var split = SiteSettingsSplit.Split(node,
            SiteSettingsSplit.ReadObject(SettingsPath),
            SiteSettingsSplit.ReadObject(SiteSettingsSplit.SettingsPathOf(siteFolder)));
        var write = ApplicationPackagerEngine.Services.Workbench.WorkbenchJson.WriteText;
        write(SiteSettingsSplit.SettingsPathOf(siteFolder), split.Site.ToJsonString(JsonOptions));
        var statePath = SiteSettingsSplit.AppStatePathOf(siteFolder);
        if (split.AppState is not null) write(statePath, split.AppState.ToJsonString(JsonOptions));
        else if (File.Exists(statePath)) write(statePath, new JsonObject().ToJsonString(JsonOptions));
        write(SettingsPath, split.Global.ToJsonString(JsonOptions));
        if (node[nameof(AppSettings.ProviderMachine)] is JsonValue pv && pv.TryGetValue<string>(out var provider) && !string.IsNullOrWhiteSpace(provider))
        {
            try { SiteCatalog.AddProvider(folderName, provider); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void PreserveUnreadable()
    {
        var siteFolder = SiteContext.ActiveSiteFolder;
        if (siteFolder is not null)
        {
            var stampSite = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var file in new[] { SiteSettingsSplit.SettingsPathOf(siteFolder), SiteSettingsSplit.AppStatePathOf(siteFolder) })
                if (File.Exists(file) && SiteSettingsSplit.IsUnreadable(file)) File.Copy(file, $"{file}.unreadable-{stampSite}", overwrite: true);
        }
        if (!File.Exists(SettingsPath)) return;
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var copy = $"{SettingsPath}.unreadable-{stamp}";
        for (var n = 2; File.Exists(copy); n++) copy = $"{SettingsPath}.unreadable-{stamp}-{n}";
        File.Copy(SettingsPath, copy);
    }
}
