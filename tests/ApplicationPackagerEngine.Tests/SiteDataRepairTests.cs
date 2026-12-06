using System.Data.SQLite;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models.Inventory;
using ApplicationPackagerEngine.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The start of the app on a site folder that another app wrote first. The PowerShell apps write migration.json into the same
/// site folders, with a completion time even when they copied nothing for APD. Each test seeds the files as those writers and
/// as an affected earlier release leave them. Site codes are fictional (AB1, CD2); hosts are under example.com.
/// </summary>
public sealed class SiteDataRepairTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "ap-siterepair-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_temp, "AppPackager");
    private string LegacyRoot => Path.Combine(_temp, "SRLPackr");
    private string Data => Path.Combine(_temp, "AppPackagerData");
    private string Suite => Path.Combine(_temp, "suite");
    private string Site(string code = "AB1") => Path.Combine(Data, "sites", code);

    public void Dispose()
    {
        SQLiteConnection.ClearAllPools();
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- seeds ----

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private static JsonObject Json(string path) => (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;

    private static string Sha(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static Dictionary<string, string> Snapshot(string folder) =>
        !Directory.Exists(folder) ? [] : Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f), Sha, StringComparer.OrdinalIgnoreCase);

    private const string UserPlan = """{ "Name": "My-Rings", "Description": "mine", "Rings": [ { "Name": "One" } ] }""";

    /// <summary>The single-site profile of a release before the site folders.</summary>
    private void SeedProfile(bool history = true)
    {
        Write(Path.Combine(Root, "settings.json"), """
        {
          "SiteCode": "AB1", "SiteCodeSaved": true,
          "ProviderMachine": "cm.ab1.example.com",
          "FileShareRoot": "\\\\files.ab1.example.com\\content$",
          "DiscoverySqlServer": "sql.ab1.example.com",
          "DiscoverySqlDatabase": "CM_AB1",
          "ContentDistribution": { "DpGroupName": "AB1 DPs", "AutoDistribute": true },
          "Wsus": { "ServerName": "wsus.ab1.example.com", "PortNumber": 8531, "UseSsl": true },
          "SiteHygiene": { "PauseSeconds": 5 },
          "OneClick": { "Action": "Report", "Destinations": { "7zip": { "ConfigMgr": true } }, "DefaultDestinations": { "ConfigMgr": false, "WSUS": true } },
          "AppStates": { "7zip": { "LatestVersion": "24.09", "CurrentVersion": "24.08" }, "idle": { "LatestVersion": "1.0", "CurrentVersion": "", "Published": {}, "NotSupported": {} } },
          "Theme": "Dark"
        }
        """);
        Write(Path.Combine(Root, "Deployments", "Rings", "My-Rings.json"), UserPlan);
        Write(Path.Combine(Root, "Deployments", "deployment-audit.jsonl"), "{\"line\":1}\n");
        Write(Path.Combine(Root, "SiteHygiene", "suppressions.json"), "{ \"items\": [] }");
        Write(Path.Combine(LegacyRoot, "CheckConfigMgrResult.csv"), "Application,Status\n7zip,Current\n");
        if (history) SeedEarlierHistory("AB1|cm.ab1.example.com");
    }

    private string EarlierHistory => Path.Combine(LegacyRoot, "history.db");

    private void SeedEarlierHistory(string? environmentKey)
    {
        Directory.CreateDirectory(LegacyRoot);
        using var scope = SiteContext.Scope(null, Data);
        new SiteOperationHistory(EarlierHistory).Record(new SiteOperationEntry("Earlier", "Publish", "7zip", SiteOperationOutcome.Succeeded, new Dictionary<string, int>()));
        var inventory = new ApplicationInventoryService(EarlierHistory);
        if (environmentKey is not null)
        {
            var parts = environmentKey.Split('|');
            inventory.RecordDestinationOutcome(new InventoryDestinationOutcome("7zip", null, InventoryEnvironmentIdentity.ConfigMgr(parts[0], parts[1]),
                "Publish", "24.08", InventoryOutcome.Succeeded, "1", DateTimeOffset.UtcNow));
        }
    }

    private static long Rows(string database, string table, string where = "")
    {
        using var connection = new SQLiteConnection($"Data Source={database};Version=3;Pooling=False;");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table} {where}";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>site.json and migration.json as the PowerShell library of the released apps writes them: no keys.</summary>
    private void PowerShellMarker(string code, bool completed, params (string Id, string Source, string Destination, string[]? Keys)[] items)
    {
        var folder = Site(code);
        if (!File.Exists(Path.Combine(folder, "site.json")))
            Write(Path.Combine(folder, "site.json"), $$"""{ "schemaVersion": 1, "siteCode": "{{code}}", "providers": ["suite.{{code.ToLowerInvariant()}}.example.com"] }""");
        var array = new JsonArray();
        foreach (var item in items)
        {
            var destination = Path.Combine(folder, item.Destination);
            var node = new JsonObject { ["id"] = item.Id, ["source"] = Path.Combine(Suite, item.Source), ["destination"] = destination, ["sha256"] = File.Exists(destination) ? Sha(destination) : "00" };
            if (item.Keys is not null) node["keys"] = new JsonArray(item.Keys.Select(k => (JsonNode)JsonValue.Create(k)!).ToArray());
            array.Add(node);
        }
        Write(Path.Combine(folder, "migration.json"), new JsonObject
        {
            ["schemaVersion"] = 1, ["kind"] = "legacy-single-site", ["startedUtc"] = "2026-12-01T00:00:00Z",
            ["completedUtc"] = completed ? "2026-12-01T00:00:00Z" : null, ["items"] = array,
        }.ToJsonString());
    }

    /// <summary>The suite launcher: the site identity and a record for the site settings.</summary>
    private void Launcher(string code = "AB1")
    {
        Write(Path.Combine(Site(code), "settings.json"), $$"""{ "SiteCode": "{{code}}", "SMSProvider": "suite.{{code.ToLowerInvariant()}}.example.com" }""");
        PowerShellMarker(code, completed: true, ("ps.site-fields", "suite.settings.json", "settings.json", null));
    }

    /// <summary>The PowerShell app: its own site settings, mostly at their defaults.</summary>
    private void PowerShellApp()
    {
        Write(Path.Combine(Site(), "settings.json"), """
        {
          "SiteCode": "AB1", "ProviderMachineName": "ps.ab1.example.com",
          "FileShareRoot": "\\\\ps-share.example.com\\content$",
          "ContentDistribution": { "AutoDistribute": false, "DPGroupName": "" },
          "Wsus": { "ServerName": "", "PortNumber": 8530, "UseSsl": false, "Classification": "Updates" },
          "DistributionOverrides": { "Apps": {} },
          "DiscoverySqlServer": "", "DiscoverySqlInstance": "", "DiscoverySqlPort": 0, "DiscoverySqlDatabase": ""
        }
        """);
        PowerShellMarker("AB1", completed: true, ("ps.site-fields", "AppPackager.preferences.json", "settings.json", null));
    }

    /// <summary>
    /// What a release with the defect leaves after it skipped the migration: the site is active, the two seed ring plans and an
    /// inventory exist in it, the per-application state moved into that inventory, and a save wrote defaults into the site settings
    /// and the provider of the site into the global file.
    /// </summary>
    private void AffectedReleaseRanAndSaved(string code = "AB1")
    {
        var site = Site(code);
        using (SiteContext.Scope(null, Data))
        {
            new RingPlanStore(() => Path.Combine(site, "deployments", "rings")).List();
            var inventory = new ApplicationInventoryService(Path.Combine(site, "results", "history.db"));
            inventory.ImportLegacyAppStates([new LegacyInventoryAppState("moved-app", "2.0", DateTimeOffset.UtcNow, "1.0", null, [])], DateTimeOffset.UtcNow);
        }
        var path = Path.Combine(site, "settings.json");
        var settings = File.Exists(path) ? Json(path) : new JsonObject();
        settings["SiteCode"] = code;
        settings["ProviderMachine"] ??= "";
        settings["DiscoverySource"] = "SqlDatabase";
        settings["DiscoverySqlServer"] = "";
        settings["DiscoverySqlDatabase"] = "";
        settings["FileShareRoot"] ??= @"\\fileserver\sccm$";
        settings["ContentDistribution"] = JsonNode.Parse("""{ "AutoDistribute": false, "DpGroupName": "", "TestCollectionName": "" }""");
        settings["DistributionOverrides"] = JsonNode.Parse("""{ "Apps": { "DpGroupName": "", "TestCollectionName": "" } }""");
        settings["Wsus"] = JsonNode.Parse("""{ "ServerName": "", "PortNumber": 8530, "UseSsl": false, "Classification": "Updates", "ApprovalGroup": "", "DeclineSuperseded": false }""");
        settings["OneClick"] = JsonNode.Parse("""{ "Destinations": {} }""");
        Write(path, settings.ToJsonString());
        var global = Json(Path.Combine(Root, "settings.json"));
        global["SiteCode"] = code;
        global["ProviderMachine"] = settings["ProviderMachine"]!.DeepClone();
        global["AppStates"] = new JsonObject();
        Write(Path.Combine(Root, "settings.json"), global.ToJsonString());
        SiteCatalog.WriteActiveSite(code, Data);
    }

    private SiteStartupResult Start() => SiteStartup.Initialize(Root, LegacyRoot, Data, _ => null);

    private void AssertEarlierDataArrived()
    {
        var site = Site();
        Assert.Equal(1, Rows(Path.Combine(site, "results", "history.db"), "SiteOperations", "WHERE tool = 'Earlier'"));
        Assert.True(File.Exists(Path.Combine(site, "deployments", "rings", "My-Rings.json")));
        Assert.True(File.Exists(Path.Combine(site, "deployments", "audit.jsonl")));
        Assert.True(File.Exists(Path.Combine(site, "hygiene", "suppressions.json")));
        Assert.True(File.Exists(Path.Combine(site, "results", "CheckConfigMgrResult.csv")));
        var settings = Json(Path.Combine(site, "settings.json"));
        Assert.Equal("sql.ab1.example.com", (string?)settings["DiscoverySqlServer"]);
        Assert.Equal("CM_AB1", (string?)settings["DiscoverySqlDatabase"]);
        Assert.Equal("AB1 DPs", (string?)settings["ContentDistribution"]!["DpGroupName"]);
        Assert.Equal("wsus.ab1.example.com", (string?)settings["Wsus"]!["ServerName"]);
        Assert.Equal(5, (int)settings["SiteHygiene"]!["PauseSeconds"]!);
        Assert.True((bool)settings["OneClick"]!["Destinations"]!["7zip"]!["ConfigMgr"]!);
        Assert.True((bool)settings["OneClick"]!["DefaultDestinations"]!["WSUS"]!);
        Assert.True(File.Exists(Path.Combine(site, SiteDataMigration.StampFileName)));
    }

    // ---- states before this build ran: another app wrote the marker, APD never ran with the site folder ----

    [Fact]
    public void AfterTheLauncherTheSingleSiteDataIsCopiedWithoutAMessage()
    {
        SeedProfile();
        Launcher();
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Equal("AB1", result.ActiveFolder);
        Assert.Null(result.Notice);
        AssertEarlierDataArrived();
        var settings = Json(Path.Combine(Site(), "settings.json"));
        Assert.Equal("cm.ab1.example.com", (string?)settings["ProviderMachine"]);
        Assert.Equal(@"\\files.ab1.example.com\content$", (string?)settings["FileShareRoot"]);
        Assert.Equal("suite.ab1.example.com", (string?)settings["SMSProvider"]);
        Assert.Equal(Sha(EarlierHistory), Sha(Path.Combine(Site(), "results", "history.db")));
    }

    [Fact]
    public void AToolRunThatCopiedNothingDoesNotStopTheCopy()
    {
        SeedProfile();
        PowerShellMarker("AB1", completed: true);
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Equal("Migrated", result.Migration?.Outcome);
        AssertEarlierDataArrived();
    }

    [Fact]
    public void AToolRunForAnotherSiteDoesNotStopTheCopyAndThatSiteGetsNothing()
    {
        SeedProfile();
        PowerShellMarker("CD2", completed: true, ("suite.site-hygiene", "SiteHygiene.prefs.json", @"tools\site-hygiene\prefs.json", null));
        var other = Snapshot(Site("CD2"));
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Equal("AB1", result.ActiveFolder);
        AssertEarlierDataArrived();
        Assert.Equal(other, Snapshot(Site("CD2")));
    }

    [Fact]
    public void AfterTheLauncherRanForTwoSitesTheSiteOfTheSettingsGetsTheData()
    {
        SeedProfile();
        Launcher("CD2");
        Launcher("AB1");
        var other = Snapshot(Site("CD2"));
        using var scope = SiteContext.Scope(null, Data);

        Start();

        AssertEarlierDataArrived();
        Assert.Equal(other, Snapshot(Site("CD2")));
    }

    [Fact]
    public void ValuesOfThePowerShellAppStayAndEveryOtherKeyIsAddedAndTheDifferenceIsReportedOnce()
    {
        SeedProfile();
        PowerShellApp();
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        AssertEarlierDataArrived();
        var settings = Json(Path.Combine(Site(), "settings.json"));
        Assert.Equal(@"\\ps-share.example.com\content$", (string?)settings["FileShareRoot"]);
        Assert.Equal("ps.ab1.example.com", (string?)settings["ProviderMachineName"]);
        Assert.Contains("Both copies are kept", result.Notice);
        var list = File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName));
        Assert.Contains("FileShareRoot", list);
        var earlier = Directory.GetFiles(Site(), SiteDataMigration.EarlierSettingsFileName, SearchOption.AllDirectories).Single();
        Assert.Contains(earlier, list);
        Assert.Equal(@"\\files.ab1.example.com\content$", (string?)Json(earlier)["FileShareRoot"]);

        // Not shown yet: a command-line start does not consume the message.
        Assert.Contains("Both copies are kept", Start().Notice);
        SiteStartup.AcknowledgeNotice(Data);
        var tree = Snapshot(Data);
        var again = Start();
        Assert.Null(again.Notice);
        Assert.Null(again.Migration);
        Assert.Equal(tree.Keys.Order(), Snapshot(Data).Keys.Order());
    }

    [Fact]
    public void AnOpenProblemOfAnotherAppDoesNotChangeTheCopyAndItsRecordsStay()
    {
        SeedProfile();
        Write(Path.Combine(Site(), "tools", "site-hygiene", "lastscan.json"), "other");
        PowerShellMarker("AB1", completed: false, ("suite.site-hygiene", "lastscan.json", @"tools\site-hygiene\lastscan.json", null));
        using var scope = SiteContext.Scope(null, Data);

        Start();

        AssertEarlierDataArrived();
        Assert.Contains(Json(Path.Combine(Site(), "migration.json"))["items"]!.AsArray(), i => (string?)i!["id"] == "suite.site-hygiene");
    }

    // ---- users who ran a release with the defect ----

    [Theory]
    [InlineData("launcher")]
    [InlineData("tool-without-items")]
    public void AfterAnAffectedReleaseRanTheDataIsRepairedWithABackup(string writer)
    {
        SeedProfile();
        if (writer == "launcher") Launcher();
        else PowerShellMarker("AB1", completed: true);
        AffectedReleaseRanAndSaved();
        var before = Snapshot(Site());
        var earlierFiles = Snapshot(LegacyRoot);
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        AssertEarlierDataArrived();
        var history = Path.Combine(Site(), "results", "history.db");
        // The state that only the newer database held moved into the restored one.
        Assert.Equal(1, Rows(history, "vendor_inventory", "WHERE packager_uid = 'moved-app'"));
        Assert.Equal(1, Rows(history, "destination_inventory", "WHERE packager_uid = '7zip'"));
        var backup = Directory.GetDirectories(Site(), SiteDataMigration.BackupFolderPrefix + "*").Single();
        Assert.Equal(before[@"settings.json"], Sha(Path.Combine(backup, "settings.json")));
        Assert.Equal(before[@"results\history.db"], Sha(Path.Combine(backup, "results", "history.db")));
        Assert.Contains(backup, result.Notice);
        Assert.Equal(earlierFiles, Snapshot(LegacyRoot));
        // The empty provider of the site is filled from the history that names it.
        Assert.Equal("cm.ab1.example.com", (string?)Json(Path.Combine(Site(), "settings.json"))["ProviderMachine"]);
        Assert.Contains("cm.ab1.example.com", SiteCatalog.Get("AB1", Data)!.Providers);

        SiteStartup.AcknowledgeNotice(Data);
        var tree = Snapshot(Data);
        var again = Start();
        Assert.Null(again.Notice);
        Assert.Null(again.Migration);
        Assert.Equal(tree.Keys.Order(), Snapshot(Data).Keys.Order());
    }

    [Fact]
    public void AfterAnAffectedReleaseRanOnValuesOfThePowerShellAppThoseValuesStay()
    {
        SeedProfile();
        PowerShellApp();
        var path = Path.Combine(Site(), "settings.json");
        var settings = Json(path);
        settings["ProviderMachine"] = "ps.ab1.example.com";
        Write(path, settings.ToJsonString());
        AffectedReleaseRanAndSaved();
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        AssertEarlierDataArrived();
        var repaired = Json(path);
        Assert.Equal(@"\\ps-share.example.com\content$", (string?)repaired["FileShareRoot"]);
        Assert.Equal("ps.ab1.example.com", (string?)repaired["ProviderMachine"]);
        Assert.Contains("Both copies are kept", result.Notice);
    }

    [Fact]
    public void WorkDoneAfterTheDefectKeepsTheNewHistoryAndNamesTheEarlierOne()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        var history = Path.Combine(Site(), "results", "history.db");
        using var scope = SiteContext.Scope(null, Data);
        new SiteOperationHistory(history).Record(new SiteOperationEntry("Later", "Publish", "7zip", SiteOperationOutcome.Succeeded, new Dictionary<string, int>()));
        var plan = Path.Combine(Site(), "deployments", "rings", "Server-Rings.json");
        Write(plan, File.ReadAllText(plan).Replace("\"CollectionID\": \"\"", "\"CollectionID\": \"AB100001\""));
        Write(Path.Combine(Root, "Deployments", "Rings", "Server-Rings.json"), UserPlan.Replace("My-Rings", "Server-Rings"));
        var kept = (Sha(history), Sha(plan));
        var earlier = Sha(EarlierHistory);

        var result = Start();

        Assert.Equal(kept, (Sha(history), Sha(plan)));
        Assert.Equal(earlier, Sha(EarlierHistory));
        Assert.Contains("Both copies are kept", result.Notice);
        var list = File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName));
        Assert.Contains(EarlierHistory, list);
        Assert.Contains("Server-Rings.json", list);
    }

    [Fact]
    public void AnUnchangedSeedPlanGivesWayToThePlanOfTheUser()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        var edited = UserPlan.Replace("My-Rings", "Server-Rings");
        Write(Path.Combine(Root, "Deployments", "Rings", "Server-Rings.json"), edited);
        using var scope = SiteContext.Scope(null, Data);

        Start();

        Assert.Equal(edited, File.ReadAllText(Path.Combine(Site(), "deployments", "rings", "Server-Rings.json")));
    }

    [Fact]
    public void ADatabaseInUseIsCopiedAtALaterStart()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        var journal = Path.Combine(Site(), "results", "history.db-journal");
        Write(journal, "busy");
        using var scope = SiteContext.Scope(null, Data);

        var first = Start();

        Assert.Contains("tries again at the next start", first.Notice);
        Assert.False(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        File.Delete(journal);
        Start();
        AssertEarlierDataArrived();
    }

    [Fact]
    public void AfterASwitchTheDataGoesToTheSiteThatTheHistoryNamesNotToTheMirroredCode()
    {
        SeedProfile();
        Launcher("AB1");
        Launcher("CD2");
        AffectedReleaseRanAndSaved("AB1");
        AffectedReleaseRanAndSaved("CD2");
        var other = Snapshot(Site("CD2"));
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Equal("CD2", result.ActiveFolder);
        Assert.Equal(other, Snapshot(Site("CD2")));
        Assert.Equal("AB1", (string?)Json(Path.Combine(Site(), "settings.json"))["SiteCode"]);
        Assert.Equal("cm.ab1.example.com", (string?)Json(Path.Combine(Site(), "settings.json"))["ProviderMachine"]);
        Assert.Equal(1, Rows(Path.Combine(Site(), "results", "history.db"), "SiteOperations", "WHERE tool = 'Earlier'"));
        Assert.Contains("belongs to ConfigMgr site AB1", result.Notice);
    }

    [Fact]
    public void WhenNothingShowsTheSiteNothingIsCopiedAndTheUserIsToldOnce()
    {
        SeedProfile(history: false);
        var global = Json(Path.Combine(Root, "settings.json"));
        global.Remove("DiscoverySqlDatabase");
        Write(Path.Combine(Root, "settings.json"), global.ToJsonString());
        Launcher("AB1");
        Launcher("CD2");
        AffectedReleaseRanAndSaved("CD2");
        var sites = Snapshot(Path.Combine(Data, "sites"));
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Null(result.Migration);
        Assert.Contains("do not show which site", result.Notice);
        Assert.Equal(sites, Snapshot(Path.Combine(Data, "sites")));
        SiteStartup.AcknowledgeNotice(Data);
        Assert.Null(Start().Notice);
    }

    // ---- users whom APD migrated: no change and no message ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUserWhomApdMigratedSeesNoChangeAndNothingRemovedComesBack(bool releaseWithoutStamp)
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        Start();
        var site = Site();
        if (releaseWithoutStamp) File.Delete(Path.Combine(site, SiteDataMigration.StampFileName));
        // The user works on: removes a plan and a setting, changes another, and then the launcher replaces the settings record.
        File.Delete(Path.Combine(site, "deployments", "rings", "My-Rings.json"));
        var path = Path.Combine(site, "settings.json");
        var settings = Json(path);
        settings.Remove("DiscoverySqlServer");
        settings["FileShareRoot"] = @"\\new.ab1.example.com\content$";
        Write(path, settings.ToJsonString());
        var marker = Json(Path.Combine(site, "migration.json"));
        foreach (var item in marker["items"]!.AsArray())
            if (((string?)item!["destination"])!.EndsWith(@"\settings.json", StringComparison.OrdinalIgnoreCase))
            {
                item["id"] = "ps.site-fields";
                item.AsObject().Remove("keys");
            }
        Write(Path.Combine(site, "migration.json"), marker.ToJsonString());
        var before = Snapshot(site);

        var result = Start();

        Assert.Null(result.Migration);
        Assert.Null(result.Notice);
        var after = Snapshot(site);
        Assert.True(after.Remove(SiteDataMigration.StampFileName));
        before.Remove(SiteDataMigration.StampFileName);
        Assert.Equal(before.OrderBy(p => p.Key), after.OrderBy(p => p.Key));
    }

    [Fact]
    public void AnUnfinishedApdMigrationThatAnotherAppCompletedStillGetsTheHistory()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        var journal = EarlierHistory + "-journal";
        Write(journal, "busy");
        Start();
        var marker = Json(Path.Combine(Site(), "migration.json"));
        marker["completedUtc"] = "2026-12-01T00:00:00Z";
        Write(Path.Combine(Site(), "migration.json"), marker.ToJsonString());
        File.Delete(journal);
        var settings = Path.Combine(Site(), "settings.json");
        File.Delete(Path.Combine(Site(), "deployments", "rings", "My-Rings.json"));
        var kept = Sha(settings);

        Start();

        Assert.Equal(Sha(EarlierHistory), Sha(Path.Combine(Site(), "results", "history.db")));
        Assert.Equal(kept, Sha(settings));
        Assert.False(File.Exists(Path.Combine(Site(), "deployments", "rings", "My-Rings.json")));
    }

    [Fact]
    public void ARunThatTriesAgainDoesNotBringBackWhatTheUserRemoved()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        var journal = EarlierHistory + "-journal";
        Write(journal, "busy");
        Start();
        var path = Path.Combine(Site(), "settings.json");
        var settings = Json(path);
        settings.Remove("DiscoverySqlServer");
        settings["Wsus"] = JsonNode.Parse("""{ "ServerName": "" }""");
        Write(path, settings.ToJsonString());
        File.Delete(Path.Combine(Site(), "deployments", "rings", "My-Rings.json"));
        File.Delete(journal);

        Start();

        var after = Json(path);
        Assert.Null(after["DiscoverySqlServer"]);
        Assert.Equal("", (string?)after["Wsus"]!["ServerName"]);
        Assert.False(File.Exists(Path.Combine(Site(), "deployments", "rings", "My-Rings.json")));
        Assert.True(File.Exists(Path.Combine(Site(), "results", "history.db")));
    }

    // ---- the shared marker ----

    [Fact]
    public void RecordsAndFieldsOfOtherWritersStayAndApdRecordsListTheirKeys()
    {
        SeedProfile();
        Write(Path.Combine(Site(), "settings.json"), """{ "SiteCode": "AB1", "SMSProvider": "suite.ab1.example.com" }""");
        // A key that the other writer lists as placed and that the file no longer holds was removed by the user.
        PowerShellMarker("AB1", completed: true, ("ps.site-fields", "suite.settings.json", "settings.json", ["SiteCode", "SMSProvider", "DiscoverySqlServer"]));
        var path = Path.Combine(Site(), "migration.json");
        var seeded = Json(path);
        seeded["items"]![0]!["extra"] = "kept";
        seeded["writerNote"] = "kept";
        Write(path, seeded.ToJsonString());
        using var scope = SiteContext.Scope(null, Data);

        Start();

        var marker = Json(path);
        Assert.Equal("kept", (string?)marker["writerNote"]);
        var items = marker["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
        var other = Assert.Single(items, i => (string?)i["id"] == "ps.site-fields");
        Assert.Equal("kept", (string?)other["extra"]);
        Assert.Equal(3, other["keys"]!.AsArray().Count);
        var own = Assert.Single(items, i => (string?)i["id"] == "settings");
        var keys = own["keys"]!.AsArray().Select(k => (string?)k).ToList();
        Assert.Contains("FileShareRoot", keys);
        Assert.DoesNotContain("DiscoverySqlServer", keys);
        Assert.Null(Json(Path.Combine(Site(), "settings.json"))["DiscoverySqlServer"]);
        var states = Json(Path.Combine(Site(), "state", "app-state.json"));
        Assert.True(states.ContainsKey("7zip"));
        Assert.False(states.ContainsKey("idle"));
    }

    [Fact]
    public void AFailureOnASiteInUseKeepsTheSiteActive()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        var blocked = Path.Combine(Site(), "settings.json.migrating");
        Directory.CreateDirectory(blocked);
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Equal("Failed", result.Migration?.Outcome);
        Assert.Equal("AB1", result.ActiveFolder);
        Assert.Contains("Nothing was deleted", result.Notice);
        Directory.Delete(blocked);
        Start();
        AssertEarlierDataArrived();
    }
}
