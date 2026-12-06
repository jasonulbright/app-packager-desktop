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

    // ---- findings of the review of the repair ----

    private SiteMigrationOptions Options(Action<string, string>? hook = null, string? folder = null) =>
        new() { Root = Root, LegacyRoot = LegacyRoot, DataRoot = Data, Hook = hook, TargetFolder = folder };

    private static string FindRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        return dir is null ? throw new FileNotFoundException(relative) : Path.Combine(dir.FullName, relative);
    }

    [Fact]
    public void ABackupThatStopsHalfWayLeavesNoHalfFolderAndTheNextStartRepairsOnce()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        using var scope = SiteContext.Scope(null, Data);

        Assert.Throws<InvalidOperationException>(() => SiteDataMigration.Run(Options((stage, _) =>
        {
            if (stage == "backup-file") throw new InvalidOperationException("stop");
        })));

        Assert.Empty(Directory.GetDirectories(Site(), SiteDataMigration.BackupFolderPrefix + "*"));
        // A folder that a killed process left is removed too.
        var stale = Path.Combine(Site(), SiteDataMigration.BackupFolderPrefix + "20250101-000000.partial");
        Write(Path.Combine(stale, "settings.json"), "{}");

        Start();

        AssertEarlierDataArrived();
        var backup = Assert.Single(Directory.GetDirectories(Site(), SiteDataMigration.BackupFolderPrefix + "*"));
        Assert.DoesNotContain(".partial", backup);
        Assert.False(Directory.Exists(stale));
        Assert.True(File.Exists(Path.Combine(backup, "results", "history.db")));
    }

    [Fact]
    public void ASecondFolderOfTheSameCodeGetsTheDataAndTheFirstFolderStaysAsItIs()
    {
        SeedProfile();
        SiteCatalog.Create("AB1", "other.ab1.example.com", dataRoot: Data);
        SiteCatalog.Create("AB1", "cm.ab1.example.com", dataRoot: Data);
        Assert.True(Directory.Exists(Site("AB1~2")));
        var first = Snapshot(Site("AB1"));
        using var scope = SiteContext.Scope(null, Data);
        // An earlier run that stopped after its first item, in the second folder.
        Assert.Throws<InvalidOperationException>(() => SiteDataMigration.Run(Options((stage, _) =>
        {
            if (stage == "item-done") throw new InvalidOperationException("crash");
        }, folder: "AB1~2")));

        var result = Start();

        var second = Site("AB1~2");
        Assert.Equal("AB1~2", result.ActiveFolder);
        Assert.Equal(1, Rows(Path.Combine(second, "results", "history.db"), "SiteOperations", "WHERE tool = 'Earlier'"));
        Assert.True(File.Exists(Path.Combine(second, "deployments", "rings", "My-Rings.json")));
        Assert.True(File.Exists(Path.Combine(second, SiteDataMigration.StampFileName)));
        Assert.Equal(first, Snapshot(Site("AB1")));
        Assert.Equal(new[] { "other.ab1.example.com" }, SiteCatalog.Get("AB1", Data)!.Providers);
        Assert.Equal(new[] { "cm.ab1.example.com" }, SiteCatalog.Get("AB1~2", Data)!.Providers);
    }

    [Fact]
    public void WhenTheFilesDoNotShowWhichFolderOfTheSameCodeNothingIsCopiedAndTheUserIsTold()
    {
        SeedProfile();
        SiteCatalog.Create("AB1", "other1.ab1.example.com", dataRoot: Data);
        SiteCatalog.Create("AB1", "other2.ab1.example.com", dataRoot: Data);
        var sites = Snapshot(Path.Combine(Data, "sites"));
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Null(result.Migration);
        Assert.Contains("more than one provider", result.Notice);
        Assert.Equal(sites, Snapshot(Path.Combine(Data, "sites")));
    }

    [Fact]
    public void AValueOfTheUserIsNotReplacedWhenItIsFalseOrOnlyAPort()
    {
        SeedProfile();
        Write(Path.Combine(Site(), "settings.json"), """
        { "SiteCode": "AB1", "ContentDistribution": { "AutoDistribute": false, "TestCollectionName": "Mine" }, "Wsus": { "PortNumber": 9999 } }
        """);
        PowerShellMarker("AB1", completed: true);
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        var settings = Json(Path.Combine(Site(), "settings.json"));
        var distribution = settings["ContentDistribution"]!;
        Assert.False((bool)distribution["AutoDistribute"]!);
        Assert.Equal("Mine", (string?)distribution["TestCollectionName"]);
        // What the site lacks is added from the earlier data.
        Assert.Equal("AB1 DPs", (string?)distribution["DpGroupName"]);
        Assert.Equal(9999, (int)settings["Wsus"]!["PortNumber"]!);
        Assert.Equal("wsus.ab1.example.com", (string?)settings["Wsus"]!["ServerName"]);
        Assert.Contains("Both copies are kept", result.Notice);
        Assert.NotEmpty(result.NoticeIds);
    }

    [Fact]
    public void ARecordThatAnotherAppAddsWhileTheRunCopiesStays()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        var marker = Path.Combine(Site(), "migration.json");
        var added = false;

        var report = SiteDataMigration.Run(Options((stage, _) =>
        {
            if (added || stage != "temp-written") return;
            added = true;
            Write(marker, new JsonObject
            {
                ["schemaVersion"] = 1, ["kind"] = "legacy-single-site",
                ["items"] = new JsonArray(new JsonObject { ["id"] = "suite.site-hygiene", ["source"] = "x", ["destination"] = Path.Combine(Site(), "tools", "a.json"), ["sha256"] = "00" }),
            }.ToJsonString());
        }));

        Assert.Equal("Migrated", report.Outcome);
        var ids = Json(marker)["items"]!.AsArray().Select(i => (string?)i!["id"]).ToList();
        Assert.Contains("suite.site-hygiene", ids);
        Assert.Contains("settings", ids);
    }

    [Fact]
    public void ACrashAfterTheHistoryWasMovedInDoesNotShowAConflictAtTheNextStart()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        using var scope = SiteContext.Scope(null, Data);
        Assert.Throws<InvalidOperationException>(() => SiteDataMigration.Run(Options((stage, _) =>
        {
            if (stage == "history-restored") throw new InvalidOperationException("crash");
        })));

        var result = Start();

        Assert.DoesNotContain("Both copies are kept", result.Notice ?? "");
        Assert.False(File.Exists(Path.Combine(Site(), SiteStartup.KeptListFileName)));
        Assert.DoesNotContain(result.Migration?.Items ?? [], i => i.Status == SiteMigrationStatus.Conflict);
        AssertEarlierDataArrived();
    }

    [Fact]
    public void AnApdRunThatStoppedAndWasCompletedByAnotherAppStillCopiesTheRestAtTheNextStart()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        Assert.Throws<InvalidOperationException>(() => SiteDataMigration.Run(Options((stage, path) =>
        {
            if (stage == "item-done" && path.EndsWith("history.db", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("crash");
        })));
        var marker = Path.Combine(Site(), "migration.json");
        var node = Json(marker);
        node["completedUtc"] = "2026-12-01T00:00:00Z";
        Write(marker, node.ToJsonString());
        Assert.False(File.Exists(Path.Combine(Site(), "hygiene", "suppressions.json")));

        Start();

        AssertEarlierDataArrived();
    }

    [Fact]
    public void OnlyTheMessagesThatWereShownAreMarkedAsSeen()
    {
        SiteDataNotices.Add(Data, "one", "First.");
        var shown = SiteDataNotices.Pending(Data).Select(p => p.Id).ToList();
        SiteDataNotices.Add(Data, "two", "Second.");

        SiteStartup.AcknowledgeNotice(Data, shown);

        Assert.Equal(new[] { "two" }, SiteDataNotices.Pending(Data).Select(p => p.Id));
        SiteStartup.AcknowledgeNotice(Data, new[] { "two" });
        Assert.Empty(SiteDataNotices.Pending(Data));
        SiteDataNotices.Add(Data, "one", "First again.");
        Assert.Empty(SiteDataNotices.Pending(Data));
    }

    [Fact]
    public void TheWindowStartsTheUpdateCheckBeforeTheMessageAndGuardsTheMessage()
    {
        var source = File.ReadAllText(FindRepoFile("src/ApplicationPackagerUI/Views/Windows/MainWindow.xaml.cs"));
        var start = source.IndexOf("async void StartUpdateCheck", StringComparison.Ordinal);
        var body = source[start..source.IndexOf("ContentRendered += StartUpdateCheck", start, StringComparison.Ordinal)];
        var message = body.IndexOf("ShowDataNoticeAsync", StringComparison.Ordinal);
        Assert.True(body.IndexOf("RunStartupCheckAsync", StringComparison.Ordinal) is var update and >= 0 && update < message);
        Assert.True(body.IndexOf("IconPackStartup", StringComparison.Ordinal) is var icons and >= 0 && icons < message);
        Assert.Contains("catch", body[message..]);
        Assert.Contains("NoticeIds", body);
    }

    [Fact]
    public void ABusyLockDoesNotBlockForLongAndDoesNotOpenAnEmptySite()
    {
        SeedProfile();
        Directory.CreateDirectory(Data);
        using var scope = SiteContext.Scope(null, Data);
        using (new FileStream(Path.Combine(Data, "apd-migration.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();

            var result = SiteStartup.Initialize(Root, LegacyRoot, Data, _ => null, TimeSpan.FromMilliseconds(200));

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
            Assert.Null(result.ActiveFolder);
            Assert.Contains("Another window or tool", result.Notice);
            Assert.False(Directory.Exists(Path.Combine(Data, "sites")));
        }

        Start();

        AssertEarlierDataArrived();
    }

    [Fact]
    public void TheAppStartsTheCopyOffTheUiThreadAndTheSetupSaveWaitsOnlyBriefly()
    {
        var app = File.ReadAllText(FindRepoFile("src/ApplicationPackagerUI/App.xaml.cs"));
        Assert.Contains("await Task.Run(() => ApplicationPackagerEngine.Services.SiteStartup.Initialize())", app);
        var settings = File.ReadAllText(FindRepoFile("src/ApplicationPackagerUI/Services/SettingsService.cs"));
        Assert.Contains("SiteStartup.Initialize(lockWait:", settings);
    }

    // ---- findings of the second review ----

    private static void Sql(string database, params string[] commands)
    {
        using var connection = new SQLiteConnection($"Data Source={database};Version=3;Pooling=False;");
        connection.Open();
        foreach (var text in commands)
        {
            using var command = connection.CreateCommand();
            command.CommandText = text;
            command.ExecuteNonQuery();
        }
    }

    [Fact]
    public void AMissingEmptyTableDoesNotHideRowsOfALaterTable()
    {
        Directory.CreateDirectory(_temp);
        var part = Path.Combine(_temp, "part.db");
        var whole = Path.Combine(_temp, "whole.db");
        Sql(part, "CREATE TABLE aa_empty (x INTEGER)", "CREATE TABLE bb_rows (x INTEGER)", "INSERT INTO bb_rows VALUES (1)");
        Sql(whole, "CREATE TABLE bb_rows (x INTEGER)");

        Assert.False(SiteHistoryContent.Includes(whole, part));

        Sql(whole, "INSERT INTO bb_rows VALUES (1)");
        Assert.True(SiteHistoryContent.Includes(whole, part));
    }

    [Fact]
    public void ACodeWithSeveralFoldersAndNoProviderInTheFilesIsNotGuessed()
    {
        SeedProfile(history: false);
        SiteCatalog.Create("AB1", "other1.ab1.example.com", dataRoot: Data);
        SiteCatalog.Create("AB1", "other2.ab1.example.com", dataRoot: Data);
        var global = Json(Path.Combine(Root, "settings.json"));
        global.Remove("ProviderMachine");
        Write(Path.Combine(Root, "settings.json"), global.ToJsonString());
        var sites = Snapshot(Path.Combine(Data, "sites"));
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Null(result.Migration);
        Assert.Contains("more than one provider", result.Notice);
        Assert.Equal(sites, Snapshot(Path.Combine(Data, "sites")));
    }

    [Fact]
    public void ADifferenceThatOnlyTheDryRunFindsIsToldBeforeTheStamp()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        Start();
        SiteStartup.AcknowledgeNotice(Data);
        File.Delete(Path.Combine(Site(), SiteDataMigration.StampFileName));
        Write(Path.Combine(Site(), "deployments", "rings", "Server-Rings.json"), UserPlan.Replace("My-Rings", "Mine-Here"));
        Write(Path.Combine(Root, "Deployments", "Rings", "Server-Rings.json"), UserPlan.Replace("My-Rings", "Server-Rings"));

        var result = Start();

        Assert.True(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        Assert.Contains("Both copies are kept", result.Notice);
        Assert.Contains("Server-Rings.json", File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName)));
    }

    // ---- findings of the third review ----

    private void BusyHistory() => Write(EarlierHistory + "-journal", "busy");

    private static string AttemptsFile(string data) => Path.Combine(data, "apd-migration-attempts.json");

    [Fact]
    public void AFlagThatIsOffInASettingsFileOfTheUserKeepsItsValueAndTheBothValuesAreListed()
    {
        SeedProfile();
        Write(Path.Combine(Site(), "settings.json"), """
        { "SiteCode": "AB1", "FileShareRoot": "\\\\mine.example.com\\content$", "ContentDistribution": { "AutoDistribute": false, "DpGroupName": "", "TestCollectionName": "" } }
        """);
        PowerShellMarker("AB1", completed: true);
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        var distribution = Json(Path.Combine(Site(), "settings.json"))["ContentDistribution"]!;
        Assert.False((bool)distribution["AutoDistribute"]!);
        Assert.Equal("AB1 DPs", (string?)distribution["DpGroupName"]);
        Assert.Contains("Both copies are kept", result.Notice);
        Assert.Contains("ContentDistribution.AutoDistribute (site false, earlier true)", File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName)));
    }

    [Fact]
    public void ASettingsFileWithNoValueOfTheUserTakesTheEarlierFlagsAndNamesTheOldValues()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        var settings = Json(Path.Combine(Site(), "settings.json"));
        Assert.True((bool)settings["ContentDistribution"]!["AutoDistribute"]!);
        Assert.Contains("ContentDistribution.AutoDistribute (site false, earlier true)", File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName)));
        var backup = Directory.GetDirectories(Site(), SiteDataMigration.BackupFolderPrefix + "*").Single();
        Assert.False((bool)Json(Path.Combine(backup, "settings.json"))["ContentDistribution"]!["AutoDistribute"]!);
        Assert.Contains("Some off settings", result.Notice);
    }

    [Fact]
    public void AFileThatStaysInUseEndsTheRepeatedCopyOfASiteInUseWithOneNotice()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        using var scope = SiteContext.Scope(null, Data);
        BusyHistory();

        SiteStartupResult last = null!;
        for (var start = 0; start < 5; start++) last = Start();

        Assert.True(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        Assert.Contains("could not copy", last.Notice);
        Assert.Contains(EarlierHistory, File.ReadAllText(Path.Combine(Site(), "apd-data-not-copied.txt")));
        Assert.True(File.Exists(EarlierHistory));
        SiteStartup.AcknowledgeNotice(Data);
        var again = Start();
        Assert.Null(again.Migration);
        Assert.Null(again.Notice);
        Assert.False(File.Exists(AttemptsFile(Data)) && Json(AttemptsFile(Data)).ContainsKey("AB1"));
    }

    [Fact]
    public void AFirstMigrationThatCannotFinishKeepsTheEarlierDataLiveAndWritesNoStamp()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        BusyHistory();

        SiteStartupResult last = null!;
        for (var start = 0; start < 6; start++) last = Start();

        Assert.Null(last.ActiveFolder);
        Assert.False(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        Assert.Contains("keeps using the earlier data", last.Notice);
        SiteStartup.AcknowledgeNotice(Data);
        Assert.Null(Start().Notice);
        // The file is free. The copy gave up, so the layout stays single-site until the marker is deleted.
        File.Delete(EarlierHistory + "-journal");
        Assert.Null(Start().ActiveFolder);
        File.Delete(Path.Combine(Site(), "apd-data-gave-up.txt"));
        Assert.Equal("AB1", Start().ActiveFolder);
        AssertEarlierDataArrived();
    }

    [Fact]
    public void TheNoticeNamesTheFilesAfterAnUnreadableFileAndStaysShort()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        for (var n = 0; n < 60; n++) Write(Path.Combine(Root, "SiteHygiene", $"extra-{n:00}.json"), "{}");
        using var scope = SiteContext.Scope(null, Data);
        using var locked = new FileStream(Path.Combine(LegacyRoot, "CheckConfigMgrResult.csv"), FileMode.Open, FileAccess.Read, FileShare.None);

        SiteStartupResult last = null!;
        for (var start = 0; start < 5; start++) last = Start();

        var list = File.ReadAllText(Path.Combine(Site(), "apd-data-not-copied.txt"));
        Assert.Contains("CheckConfigMgrResult.csv", list);
        Assert.Contains("extra-59.json", list);
        Assert.Contains("suppressions.json", list);
        Assert.Contains("could not copy", last.Notice);
        Assert.True(last.Notice!.Length < 1500);
    }

    [Fact]
    public void OnlyTheStartOfTheAppCountsAndACleanRunStartsTheCountAgain()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        using var scope = SiteContext.Scope(null, Data);
        BusyHistory();
        for (var n = 0; n < 8; n++) SiteStartup.Initialize(Root, LegacyRoot, Data, _ => null, countStarts: false);
        Assert.False(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        Start();
        Start();
        Assert.Equal(2, (int)Json(AttemptsFile(Data))["AB1"]!);

        File.Delete(EarlierHistory + "-journal");
        Start();

        Assert.False(Json(AttemptsFile(Data)).ContainsKey("AB1"));
    }

    [Fact]
    public void AGiveUpStillTellsWhatWasCopiedAndWritesTheNoticeBeforeTheStamp()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        Write(AttemptsFile(Data), """{ "AB1": 4 }""");
        BusyHistory();
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.True(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        Assert.Contains("copied earlier data", result.Notice);
        Assert.Contains("could not copy", result.Notice);
        Assert.True(File.Exists(Path.Combine(Site(), "deployments", "rings", "My-Rings.json")));
    }

    [Fact]
    public void TheProviderOfTheSettingsPicksTheFolderWhenTheHistoryNamesNone()
    {
        SeedProfile(history: false);
        SiteCatalog.Create("AB1", "other.ab1.example.com", dataRoot: Data);
        SiteCatalog.Create("AB1", "cm.ab1.example.com", dataRoot: Data);
        var first = Snapshot(Site("AB1"));
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Equal("AB1~2", result.ActiveFolder);
        Assert.True(File.Exists(Path.Combine(Site("AB1~2"), "deployments", "rings", "My-Rings.json")));
        Assert.Equal(first, Snapshot(Site("AB1")));
    }

    [Fact]
    public void AJournalThatCannotBeReadIsRenamedAndKeptAndTheRunGoesOn()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        var marker = Path.Combine(Site(), "migration.json");
        Write(marker, "{not json");

        var atStart = Start();

        var kept = Directory.GetFiles(Site(), "migration.json.unreadable-*");
        Assert.Equal("{not json", File.ReadAllText(Assert.Single(kept)));
        Assert.Contains(kept[0], atStart.Notice);
        AssertEarlierDataArrived();
        Assert.Contains(Json(marker)["items"]!.AsArray(), i => (string?)i!["id"] == "settings");

        // The journal becomes unreadable while a run copies.
        File.Delete(marker);
        File.Delete(Path.Combine(Site(), SiteDataMigration.StampFileName));
        File.Delete(Path.Combine(Site(), "deployments", "audit.jsonl"));
        var damaged = false;
        var report = SiteDataMigration.Run(Options((stage, _) =>
        {
            if (damaged || stage != "temp-written") return;
            damaged = true;
            Write(marker, "{not json");
        }));

        Assert.NotEqual("Failed", report.Outcome);
        Assert.Equal(2, Directory.GetFiles(Site(), "migration.json.unreadable-*").Length);
        Assert.True(File.Exists(Path.Combine(Site(), "deployments", "audit.jsonl")));
    }

    [Fact]
    public void ARenamedSpellingIsReadByApdAndByThePowerShellApp()
    {
        SeedProfile();
        Write(Path.Combine(Root, "settings.json"), """{ "SiteCode": "AB1", "SiteCodeSaved": true, "ContentDistribution": { "DpGroupName": "AB1 DPs" } }""");
        Directory.Delete(Path.Combine(Root, "Deployments"), recursive: true);
        Directory.Delete(Path.Combine(Root, "SiteHygiene"), recursive: true);
        Write(Path.Combine(Site(), "settings.json"), """{ "SiteCode": "AB1", "ContentDistribution": { "DPGroupName": "AB1 DPs" } }""");
        PowerShellMarker("AB1", completed: true);
        using var scope = SiteContext.Scope(null, Data);

        Start();

        var text = File.ReadAllText(Path.Combine(Site(), "settings.json"));
        var node = Json(Path.Combine(Site(), "settings.json"));
        Assert.True(node["ContentDistribution"]!.AsObject().ContainsKey("DpGroupName"));
        Assert.False(node["ContentDistribution"]!.AsObject().ContainsKey("DPGroupName"));
        // APD reads the exact name; the PowerShell app reads the name without regard to case.
        var apd = System.Text.Json.JsonSerializer.Deserialize<ApplicationPackagerUI.Models.AppSettings>(text)!;
        Assert.Equal("AB1 DPs", apd.ContentDistribution.DpGroupName);
        var powerShell = System.Text.Json.JsonSerializer.Deserialize<ApplicationPackagerUI.Models.AppSettings>(text,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal("AB1 DPs", powerShell.ContentDistribution.DpGroupName);
    }

    // ---- findings of the fourth review ----

    [Fact]
    public void AGiveUpAlsoListsTheDifferencesThatTheStoppedRunNeverReached()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        // The ring plan differs on both sides. The run stops at the locked file before it reaches the plan.
        Write(Path.Combine(Site(), "deployments", "rings", "My-Rings.json"), """{ "Name": "My-Rings", "Description": "changed here", "Rings": [ { "Name": "Two" } ] }""");
        using var scope = SiteContext.Scope(null, Data);
        using var locked = new FileStream(Path.Combine(LegacyRoot, "CheckConfigMgrResult.csv"), FileMode.Open, FileAccess.Read, FileShare.None);

        SiteStartupResult last = null!;
        for (var start = 0; start < 5; start++) last = Start();

        Assert.True(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        Assert.Contains("My-Rings.json", File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName)));
        Assert.Contains("Both copies are kept", last.Notice);
    }

    [Fact]
    public void AFirstCopyThatGaveUpKeepsTheSingleSiteLayoutAndDoesNotRunAgain()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        BusyHistory();
        SiteStartupResult last = null!;
        for (var start = 0; start < 5; start++) last = Start();
        var marker = Path.Combine(Site(), "apd-data-gave-up.txt");
        Assert.True(File.Exists(marker));
        Assert.Contains("does not try again", last.Notice);
        SiteStartup.AcknowledgeNotice(Data);
        File.Delete(EarlierHistory + "-journal");
        var tree = Snapshot(Data);

        var next = Start();

        Assert.Null(next.ActiveFolder);
        Assert.Null(next.Notice);
        Assert.Null(next.Migration);
        Assert.Equal(tree, Snapshot(Data));
        // Deleting the marker tries again.
        File.Delete(marker);
        Assert.Equal("AB1", Start().ActiveFolder);
        AssertEarlierDataArrived();
    }

    [Fact]
    public void AGiveUpWithNoEarlierFileToNameSaysWhatFailed()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        Start();
        AssertEarlierDataArrived();
        // Everything is copied. Only the identity file is missing, and a folder stands in its place: no earlier file is left to name.
        File.Delete(Path.Combine(Site(), SiteDataMigration.StampFileName));
        File.Delete(Path.Combine(Site(), "migration.json"));
        File.Delete(Path.Combine(Site(), "site.json"));
        Directory.CreateDirectory(Path.Combine(Site(), "site.json"));
        Write(AttemptsFile(Data), """{ "AB1": 4 }""");

        var result = Start();

        Assert.DoesNotContain("0 earlier files", result.Notice);
        Assert.Contains("site.json", result.Notice);
        Assert.Contains("site.json", File.ReadAllText(Path.Combine(Site(), "apd-data-not-copied.txt")));
    }

    [Fact]
    public void AStampLessUserWhoseJournalWasKeptGetsTheBackupFirstAndLosesNothing()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        var history = Path.Combine(Site(), "results", "history.db");
        using var scope = SiteContext.Scope(null, Data);
        new SiteOperationHistory(history).Record(new SiteOperationEntry("Later", "Publish", "7zip", SiteOperationOutcome.Succeeded, new Dictionary<string, int>()));
        Write(Path.Combine(Site(), "migration.json"), "{not json");
        var before = Snapshot(Site());
        var earlier = Sha(EarlierHistory);

        Start();

        var backup = Directory.GetDirectories(Site(), SiteDataMigration.BackupFolderPrefix + "*").Single();
        Assert.Equal(before[@"settings.json"], Sha(Path.Combine(backup, "settings.json")));
        Assert.Equal(before[@"results\history.db"], Sha(Path.Combine(backup, "results", "history.db")));
        Assert.Equal("{not json", File.ReadAllText(Assert.Single(Directory.GetFiles(Site(), "migration.json.unreadable-*"))));
        Assert.Equal(1, Rows(history, "SiteOperations", "WHERE tool = 'Later'"));
        // The earlier history stays where it is and the list names it: nothing is lost.
        Assert.Equal(earlier, Sha(EarlierHistory));
        Assert.Contains(EarlierHistory, File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName)));
        Assert.True(File.Exists(Path.Combine(Site(), "deployments", "rings", "My-Rings.json")));
    }

    private void SpellingScenario(string siteSettings)
    {
        SeedProfile();
        Write(Path.Combine(Root, "settings.json"), """{ "SiteCode": "AB1", "SiteCodeSaved": true, "ContentDistribution": { "DpGroupName": "AB1 DPs" } }""");
        Directory.Delete(Path.Combine(Root, "Deployments"), recursive: true);
        Directory.Delete(Path.Combine(Root, "SiteHygiene"), recursive: true);
        Write(Path.Combine(Site(), "settings.json"), siteSettings);
        PowerShellMarker("AB1", completed: true, ("ps.site-fields", "AppPackager.preferences.json", "settings.json", null));
    }

    private SiteMigrationReport PlanAb1() =>
        SiteDataMigration.Plan(new SiteMigrationOptions { Root = Root, LegacyRoot = LegacyRoot, DataRoot = Data, TargetSite = "AB1", TargetFolder = "AB1" });

    [Fact]
    public void ADryRunPlansTheRenameOfASpellingThatOnlyTheOtherAppHolds()
    {
        SpellingScenario("""{ "SiteCode": "AB1", "ContentDistribution": { "DPGroupName": "AB1 DPs" } }""");
        using var scope = SiteContext.Scope(null, Data);

        var plan = PlanAb1();

        var row = Assert.Single(plan.Items, i => i.Id == "settings");
        Assert.Equal(SiteMigrationStatus.Planned, row.Status);
        Assert.Contains(SiteDataMigration.RenamedMarker, row.Detail);
    }

    [Fact]
    public void ADryRunDoesNotPlanAFileThatAlreadyHoldsTheSpellingOfApd()
    {
        SpellingScenario("""{ "SiteCode": "AB1", "ContentDistribution": { "DPGroupName": "AB1 DPs", "DpGroupName": "AB1 DPs" } }""");
        using var scope = SiteContext.Scope(null, Data);

        var plan = PlanAb1();

        Assert.DoesNotContain(plan.Items, i => i.Id == "settings" && i.Status == SiteMigrationStatus.Planned);
    }

    [Fact]
    public void ASettingsRowThatOnlyHoldsTheOtherSpellingIsRenamedBeforeTheStamp()
    {
        SpellingScenario("""{ "SiteCode": "AB1", "ContentDistribution": { "DPGroupName": "AB1 DPs" } }""");
        using var scope = SiteContext.Scope(null, Data);
        Start();
        // The PowerShell app saves its spelling again and replaces the record of the settings file. APD records stay for the other files.
        var settingsFile = Path.Combine(Site(), "settings.json");
        Write(settingsFile, """{ "SiteCode": "AB1", "ContentDistribution": { "DPGroupName": "AB1 DPs" } }""");
        var markerFile = Path.Combine(Site(), "migration.json");
        var marker = Json(markerFile);
        foreach (var item in marker["items"]!.AsArray().Where(i => (string?)i!["id"] == "settings")) item!["id"] = "ps.site-fields";
        Write(markerFile, marker.ToJsonString());
        File.Delete(Path.Combine(Site(), SiteDataMigration.StampFileName));

        Start();

        var text = File.ReadAllText(settingsFile);
        Assert.True(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        Assert.Equal("AB1 DPs", System.Text.Json.JsonSerializer.Deserialize<ApplicationPackagerUI.Models.AppSettings>(text)!.ContentDistribution.DpGroupName);
    }

    [Fact]
    public void AnEnvironmentVariableSiteStaysOutOfUseWhileAnotherProcessCopies()
    {
        SeedProfile();
        Directory.CreateDirectory(Data);
        using var scope = SiteContext.Scope(null, Data);
        using (new FileStream(Path.Combine(Data, "apd-migration.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var result = SiteStartup.Initialize(Root, LegacyRoot, Data, name => name == SiteDataPaths.SuiteSiteVariable ? "CD2" : null, TimeSpan.FromMilliseconds(200));

            Assert.Null(result.ActiveFolder);
            Assert.False(Directory.Exists(Site("CD2")));
            Assert.Contains("Another window or tool", result.Notice);
        }
    }

    [Fact]
    public void AValueThatIsNamedLikeASecretNeverAppearsInTheNoticeOrTheList()
    {
        SeedProfile();
        Write(Path.Combine(Site(), "settings.json"), """{ "SiteCode": "AB1", "SiteHygiene": { "ApiKey": "TOPSECRET-VALUE", "PauseSeconds": 9 } }""");
        PowerShellMarker("AB1", completed: true);
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        var list = File.ReadAllText(Path.Combine(Site(), SiteStartup.KeptListFileName));
        Assert.Contains("SiteHygiene", list);
        Assert.DoesNotContain("TOPSECRET-VALUE", list);
        Assert.DoesNotContain("TOPSECRET-VALUE", result.Notice ?? "");
        Assert.DoesNotContain("TOPSECRET-VALUE", File.ReadAllText(Path.Combine(Data, "apd-data-notices.json")));
    }

    [Fact]
    public void AFirstCopyThatStopsAfterTheHistoryWasCopiedStillKeepsTheEarlierDataLive()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        var suppressions = Path.Combine(Root, "SiteHygiene", "suppressions.json");
        using (new FileStream(suppressions, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Start();
            Assert.True(File.Exists(Path.Combine(Site(), "results", "history.db")));
            Assert.Null(Start().ActiveFolder);
            for (var start = 0; start < 3; start++) Start();

            Assert.True(File.Exists(Path.Combine(Site(), "apd-data-gave-up.txt")));
            Assert.False(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
            Assert.Null(Start().ActiveFolder);
        }

        File.Delete(Path.Combine(Site(), "apd-data-gave-up.txt"));
        Assert.Equal("AB1", Start().ActiveFolder);
        Assert.True(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        AssertEarlierDataArrived();
    }

    [Fact]
    public void AMarkerOfAnotherSiteFolderDoesNotKeepThisSiteInTheSingleSiteLayout()
    {
        SeedProfile();
        Write(Path.Combine(Site("CD2"), "apd-data-gave-up.txt"), "gave up");
        using var scope = SiteContext.Scope(null, Data);

        var result = Start();

        Assert.Equal("AB1", result.ActiveFolder);
        AssertEarlierDataArrived();
    }

    [Fact]
    public void AGiveUpWhoseMarkerCannotBeWrittenStartsTheCountAgain()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        BusyHistory();
        // A folder stands in the place of the marker file, so the write fails.
        Directory.CreateDirectory(Path.Combine(Site(), "apd-data-gave-up.txt"));

        for (var start = 0; start < 5; start++) Start();

        Assert.False(File.Exists(AttemptsFile(Data)) && Json(AttemptsFile(Data)).ContainsKey("AB1"));
    }

    [Fact]
    public void AFirstCopyMarkerThatOutlivedTheStampIsDeletedAtTheNextStart()
    {
        SeedProfile();
        using var scope = SiteContext.Scope(null, Data);
        Start();
        var marker = Path.Combine(Site(), SiteStartup.FirstCopyFileName);
        // A clean first run deletes the marker and writes the stamp.
        Assert.False(File.Exists(marker));
        Assert.True(File.Exists(Path.Combine(Site(), SiteDataMigration.StampFileName)));
        // A crash between the stamp and the delete leaves the marker behind.
        Write(marker, "left");

        var result = Start();

        Assert.Equal("AB1", result.ActiveFolder);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void AFolderThatHoldsOnlyTheFirstCopyMarkerIsRemovedAndOtherFoldersStay()
    {
        var alone = Site("EF1");
        Write(Path.Combine(alone, SiteStartup.FirstCopyFileName), "x");
        var other = Site("GH1");
        Write(Path.Combine(other, SiteStartup.FirstCopyFileName), "x");
        Write(Path.Combine(other, "site.json"), "{}");

        SiteStartup.RemoveMarkerOnlyFolder(alone);
        SiteStartup.RemoveMarkerOnlyFolder(other);

        Assert.False(Directory.Exists(alone));
        Assert.True(File.Exists(Path.Combine(other, "site.json")));
        Assert.True(File.Exists(Path.Combine(other, SiteStartup.FirstCopyFileName)));
    }

    [Fact]
    public void AUserWhoseSiteIsInUseGetsNoFirstCopyMarkerEvenWhenTheCopyIsUnfinished()
    {
        SeedProfile();
        Launcher();
        AffectedReleaseRanAndSaved();
        using var scope = SiteContext.Scope(null, Data);
        BusyHistory();

        Start();

        Assert.False(File.Exists(Path.Combine(Site(), SiteStartup.FirstCopyFileName)));

    }
}
