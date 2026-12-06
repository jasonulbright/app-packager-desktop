using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Tests.SiteHygiene;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The settings store of the per-site layout (Q-112d) through the real SettingsService: global and site values, the switch,
/// and secrets that stay global. Each test has its own data root. Site codes are fictional (AB1, CD2); hosts are under example.com.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SettingsServiceSiteTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-settings-site-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _saved = [];

    public SettingsServiceSiteTests()
    {
        foreach (var name in new[] { AppDataPaths.DataRootVariable, SettingsService.LauncherSiteCodeVariable, SettingsService.LauncherProviderVariable, SiteDataPaths.AppSiteVariable })
            _saved[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(AppDataPaths.DataRootVariable, _root);
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, null);
        Environment.SetEnvironmentVariable(SettingsService.LauncherProviderVariable, null);
        Environment.SetEnvironmentVariable(SiteDataPaths.AppSiteVariable, null);
        Directory.CreateDirectory(AppDataPaths.Root);
    }

    public void Dispose()
    {
        SiteContext.Deactivate();
        foreach (var (name, value) in _saved) Environment.SetEnvironmentVariable(name, value);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static string SiteFile(string folder) => Path.Combine(SiteDataPaths.GetSiteFolder(folder), "settings.json");

    private static AppSettings FirstSave(SettingsService service)
    {
        var s = service.Load();
        s.SiteCode = "AB1";
        s.ProviderMachine = "cm.ab1.example.com";
        s.FileShareRoot = @"\\files.ab1.example.com\content$";
        s.DiscoverySqlServer = "sql.ab1.example.com";
        s.CompanyName = "Example Corp";
        s.GitHubTokenProtected = "FAKE_PROTECTED_TOKEN";
        service.SaveOperatorEdit(s);
        return s;
    }

    [Fact]
    public void TheFirstSaveOfASiteCodeStartsThePerSiteLayout()
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();

        FirstSave(service);

        Assert.Equal("AB1", SiteContext.ActiveFolderName);
        var site = (JsonObject)JsonNode.Parse(File.ReadAllText(SiteFile("AB1")))!;
        Assert.Equal("sql.ab1.example.com", (string?)site["DiscoverySqlServer"]);
        Assert.Equal(@"\\files.ab1.example.com\content$", (string?)site["FileShareRoot"]);
        Assert.Null(site["CompanyName"]);
        var loaded = new SettingsService().Load();
        Assert.Equal("AB1", loaded.SiteCode);
        Assert.Equal("sql.ab1.example.com", loaded.DiscoverySqlServer);
        Assert.Equal("Example Corp", loaded.CompanyName);
    }

    /// <summary>A site that the app saved itself, then the earlier single-site settings with the flag on. Returns the site file after the start.</summary>
    private JsonObject StartOnSavedSite(string sqlServer, string? earlierSqlServer, bool withOtherOneClickValues)
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        var s = service.Load();
        s.SiteCode = "AB1";
        s.ProviderMachine = "cm.ab1.example.com";
        s.DiscoverySqlServer = sqlServer;
        s.OneClick.DefaultDestinations = new DestinationSet { ConfigMgr = true };
        service.SaveOperatorEdit(s);
        var siteFile = SiteFile("AB1");
        var site = (JsonObject)JsonNode.Parse(File.ReadAllText(siteFile))!;
        Assert.Equal("cm.ab1.example.com", (string?)site["ProviderMachine"]);
        if (withOtherOneClickValues)
        {
            site["OneClick"]!["Action"] = "Report";
            site["OneClick"]!["DefaultCadenceDays"] = 7;
            File.WriteAllText(siteFile, site.ToJsonString());
        }
        // The earlier single-site settings held the flag on.
        var global = (JsonObject)JsonNode.Parse(File.ReadAllText(SettingsService.SettingsPath))!;
        global["SiteCodeSaved"] = true;
        global["ContentDistribution"] = JsonNode.Parse("""{ "AutoDistribute": true, "DpGroupName": "AB1 DPs" }""");
        if (earlierSqlServer is not null) global["DiscoverySqlServer"] = earlierSqlServer;
        File.WriteAllText(SettingsService.SettingsPath, global.ToJsonString());
        // The copy of the earlier data has not run for this site: no stamp and no journal.
        foreach (var name in new[] { SiteDataMigration.StampFileName, SiteDataMigration.MarkerFileName })
            File.Delete(Path.Combine(SiteDataPaths.GetSiteFolder("AB1"), name));

        SiteStartup.Initialize(AppDataPaths.Root, Path.Combine(_root, "legacy"), null, _ => null);

        return (JsonObject)JsonNode.Parse(File.ReadAllText(siteFile))!;
    }

    [Fact]
    public void ASiteFileThatTheAppSavedItselfTakesTheFlagsOfTheEarlierData()
    {
        var merged = StartOnSavedSite("sql.ab1.example.com", "sql.ab1.example.com", withOtherOneClickValues: true);

        Assert.True((bool)merged["ContentDistribution"]!["AutoDistribute"]!);
        Assert.Equal("AB1 DPs", (string?)merged["ContentDistribution"]!["DpGroupName"]);
    }

    [Fact]
    public void ASqlServerThatTheUserTypedMakesAnOffFlagAChoiceThatStays()
    {
        var merged = StartOnSavedSite("sql.typed.example.com", earlierSqlServer: "sql.old.example.com", withOtherOneClickValues: false);

        Assert.False((bool)merged["ContentDistribution"]!["AutoDistribute"]!);
        Assert.Equal("sql.typed.example.com", (string?)merged["DiscoverySqlServer"]);
    }

    [Fact]
    public void SecretsAndTokensAreWrittenToTheGlobalFileOnly()
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        FirstSave(service);

        Assert.Contains("FAKE_PROTECTED_TOKEN", File.ReadAllText(SettingsService.SettingsPath));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppDataPaths.Root, "sites"), "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("FAKE_PROTECTED_TOKEN", File.ReadAllText(file));
    }

    [Fact]
    public void SwitchingShowsTheOtherSitesDataAndNothingOfTheFirst()
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        FirstSave(service);
        var manager = new SiteManager(() => null);

        var added = manager.AddSite("CD2", "cm.cd2.example.com", "Lab", _ => SiteReuseAnswer.Cancel);

        Assert.Equal(SiteSwitchOutcome.Switched, added.Outcome);
        var underCd2 = service.Load();
        Assert.Equal("CD2", underCd2.SiteCode);
        Assert.Equal("cm.cd2.example.com", underCd2.ProviderMachine);
        Assert.NotEqual("sql.ab1.example.com", underCd2.DiscoverySqlServer);
        Assert.NotEqual(@"\\files.ab1.example.com\content$", underCd2.FileShareRoot);
        // Global values stay visible.
        Assert.Equal("Example Corp", underCd2.CompanyName);
        Assert.Equal("FAKE_PROTECTED_TOKEN", underCd2.GitHubTokenProtected);

        underCd2.DiscoverySqlServer = "sql.cd2.example.com";
        service.SaveOperatorEdit(underCd2);

        // Back to AB1: its values return, and the values of CD2 are not there.
        Assert.Equal(SiteSwitchOutcome.Switched, manager.Switch("AB1").Outcome);
        var backOnAb1 = service.Load();
        Assert.Equal("AB1", backOnAb1.SiteCode);
        Assert.Equal("sql.ab1.example.com", backOnAb1.DiscoverySqlServer);
        Assert.Equal(@"\\files.ab1.example.com\content$", backOnAb1.FileShareRoot);
        Assert.Equal("cm.ab1.example.com", backOnAb1.ProviderMachine);
        Assert.DoesNotContain("cd2", File.ReadAllText(SiteFile("AB1")), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sql.cd2.example.com", File.ReadAllText(SiteFile("CD2")));
    }

    [Fact]
    public void ASaveWritesOnlyTheActiveSiteFolder()
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        FirstSave(service);
        var manager = new SiteManager(() => null);
        manager.AddSite("CD2", "cm.cd2.example.com", null, _ => SiteReuseAnswer.Cancel);
        var ab1Before = File.ReadAllText(SiteFile("AB1"));
        var ab1Stamp = File.GetLastWriteTimeUtc(SiteFile("AB1"));

        var s = service.Load();
        s.FileShareRoot = @"\\files.cd2.example.com\content$";
        service.Save(s);

        Assert.Equal(ab1Before, File.ReadAllText(SiteFile("AB1")));
        Assert.Equal(ab1Stamp, File.GetLastWriteTimeUtc(SiteFile("AB1")));
        Assert.Contains("files.cd2.example.com", File.ReadAllText(SiteFile("CD2")));
    }

    [Fact]
    public void ASaveCannotChangeTheSiteCodeOfTheActiveSite()
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        FirstSave(service);

        var s = service.Load();
        s.SiteCode = "ZZ9";
        service.Save(s);

        Assert.Equal("AB1", service.Load().SiteCode);
        Assert.False(Directory.Exists(Path.Combine(AppDataPaths.Root, "sites", "ZZ9")));
    }

    [Fact]
    public void AnEarlierVersionsGlobalFileKeepsItsSiteValuesAfterTheFirstSave()
    {
        using var scope = SiteContext.Scope(null);
        // Copy and keep: a single-site settings.json is read, the site starts from the migration, and the old keys stay in the global file.
        File.WriteAllText(SettingsService.SettingsPath, """
        { "SiteCode": "AB1", "SiteCodeSaved": true, "ProviderMachine": "cm.ab1.example.com", "DiscoverySqlServer": "sql.ab1.example.com", "FirstRunCompleted": true }
        """);
        SiteStartup.Initialize();
        var service = new SettingsService();

        var s = service.Load();
        Assert.Equal("sql.ab1.example.com", s.DiscoverySqlServer);
        s.CompanyName = "Example Corp";
        service.Save(s);

        var global = (JsonObject)JsonNode.Parse(File.ReadAllText(SettingsService.SettingsPath))!;
        Assert.Equal("sql.ab1.example.com", (string?)global["DiscoverySqlServer"]);
        Assert.Equal("Example Corp", (string?)global["CompanyName"]);
    }

    /// <summary>Q-129: settings written by the single-site layout (SQL server, database, provider) still reach the Discover request after the migration into the site folder.</summary>
    [Theory]
    [InlineData("sql01.corp.example.com\\SCCM,2433", "CM_ABC")]
    [InlineData("sql01.corp.example.com", "CM_ABC")]
    [InlineData("", "")]
    public async Task SettingsOfTheSingleSiteLayoutStillReachTheDiscoverRequestAfterTheMigration(string sqlServer, string sqlDatabase)
    {
        using var scope = SiteContext.Scope(null);
        var legacy = new JsonObject
        {
            ["SiteCode"] = "ABC", ["SiteCodeSaved"] = true, ["ProviderMachine"] = "cm.corp.example.com", ["FirstRunCompleted"] = true,
            ["DiscoverySqlServer"] = sqlServer, ["DiscoverySqlDatabase"] = sqlDatabase,
            ["HiddenApplications"] = new JsonArray("git"), ["DiscoveryDismissed"] = new JsonArray("grepwin"),
        };
        File.WriteAllText(SettingsService.SettingsPath, legacy.ToJsonString());
        SiteStartup.Initialize();
        Assert.Equal("ABC", SiteContext.ActiveFolderName);
        var service = new SettingsService();

        DiscoveryRequest? seen = null;
        var runner = new DiscoveryRunner(new CapturingDiscovery(r => seen = r), service.Load, service.Save,
            _ => Task.FromResult<IReadOnlyList<DiscoveryPackager>>([new DiscoveryPackager("git", "Git", "Git", "Git", "Git", null, null)]),
            _ => Task.FromResult<IReadOnlyList<CmSiteDrive>>([]));
        var outcome = await runner.ScanAsync(CancellationToken.None);

        Assert.True(outcome.Ok, outcome.Message);
        Assert.Equal(("ABC", "cm.corp.example.com", sqlServer, sqlDatabase), (seen!.SiteCode, seen.ProviderMachineName, seen.ServerOverride, seen.DatabaseOverride));
        Assert.Equal(["git"], seen.HiddenIds);
        Assert.Equal(["grepwin"], seen.DismissedIds);
        // The values now live in the site file, and a save does not lose them.
        var settings = service.Load();
        service.Save(settings);
        var site = (JsonObject)JsonNode.Parse(File.ReadAllText(SiteFile("ABC")))!;
        Assert.Equal(sqlServer, (string?)site["DiscoverySqlServer"] ?? "");
        Assert.Equal(sqlDatabase, (string?)site["DiscoverySqlDatabase"] ?? "");
    }

    private sealed class CapturingDiscovery(Action<DiscoveryRequest> capture) : IDiscoveryService
    {
        public Task<DiscoveryResult> ScanAsync(DiscoveryRequest request, CancellationToken ct)
        {
            capture(request);
            return Task.FromResult(new DiscoveryResult([], "Discovered 0 apps."));
        }
    }

    [Fact]
    public void ADamagedSiteFileIsNeverReplacedByDefaultsAndAnOperatorSaveKeepsACopy()
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        FirstSave(service);
        File.WriteAllText(SiteFile("AB1"), "{ \"DiscoverySqlServer\": ");

        var loaded = service.Load();
        Assert.True(service.IsFileUnreadable);
        loaded.CompanyName = "Changed";
        service.Save(loaded);
        Assert.Equal("{ \"DiscoverySqlServer\": ", File.ReadAllText(SiteFile("AB1")));

        service.SaveOperatorEdit(loaded);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(SiteFile("AB1"))!, "settings.json.unreadable-*"));
    }

    [Fact]
    public void WithNoSiteActiveTheSingleSiteFileIsWrittenAsBefore()
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        var s = service.Load();
        s.DiscoverySqlServer = "sql.single.example.com";

        service.Save(s);

        Assert.Null(SiteContext.ActiveFolderName);
        Assert.Contains("sql.single.example.com", File.ReadAllText(SettingsService.SettingsPath));
        Assert.False(Directory.Exists(Path.Combine(AppDataPaths.Root, "sites")));
    }

    // ---- the site database connection while the settings cannot be read (Q-186 review) ----------

    private static SettingsService WithSqlLogin()
    {
        var service = new SettingsService();
        FirstSave(service);
        var s = service.Load();
        s.SiteDatabaseSignIn = new SiteDatabaseSignInSettings { Account = "SqlLogin", UserName = "apd_reader" };
        s.DiscoverySqlDatabase = "CM_AB1";
        SiteDatabaseCredentialStore.Store(s, "Fake-Value-1");
        service.SaveOperatorEdit(s);
        return service;
    }

    private static DiscoveryRunner Runner(SettingsService service, Action<DiscoveryRequest> capture) => new(
        new CapturingDiscovery(capture), service.Load, service.Save,
        _ => Task.FromResult<IReadOnlyList<DiscoveryPackager>>([]),
        _ => Task.FromResult<IReadOnlyList<CmSiteDrive>>([]));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhileTheSiteSettingsCannotBeReadNoSiteDatabaseConnectionStarts(bool locked)
    {
        using var scope = SiteContext.Scope(null);
        var service = WithSqlLogin();
        FileStream? hold = null;
        if (locked) hold = new FileStream(SiteFile("AB1"), FileMode.Open, FileAccess.Read, FileShare.None);
        else File.WriteAllText(SiteFile("AB1"), "{ ");
        try
        {
            var requests = new List<DiscoveryRequest>();
            var runner = Runner(service, requests.Add);
            var scan = await runner.ScanAsync(CancellationToken.None);
            var test = await runner.TestConnectionAsync(service.Load(), CancellationToken.None);

            Assert.Empty(requests);
            Assert.All(new[] { scan, test }, o =>
            {
                Assert.False(o.Ok);
                Assert.Contains("The settings cannot be read", o.Message);
            });

            var sql = new FakeSqlHost();
            var live = new SiteHygieneLiveService(new ThrowingSession(ConfigMgrFailure.DriveNotConnected), sql.Runner,
                connection: () => new ConfigMgrConnection("AB1", "cm.ab1.example.com"), runWithInput: sql.InputRunner);
            var settings = SiteHygieneLivePreferences.ToLiveSettings(service.Load()) with { SqlServer = "sql.ab1.example.com", SqlDatabase = "CM_AB1" };
            var snapshot = await live.RefreshAsync(settings, new HashSet<LiveView> { LiveView.ClientHealth }, new Progress<string>(), CancellationToken.None);
            var message = await live.TestSqlAsync(settings, CancellationToken.None);

            Assert.Empty(sql.Scripts);
            Assert.Contains("The settings cannot be read", snapshot.Views[LiveView.ClientHealth].Message);
            Assert.Contains("The settings cannot be read", message);
        }
        finally { hold?.Dispose(); }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ASiteFileThatLocksDuringALoadNeverGivesAQuietLoadOfOtherValues(int atRead)
    {
        using var scope = SiteContext.Scope(null);
        var service = WithSqlLogin();
        var s = service.Load();
        s.DiscoverySqlServer = "sql2.ab1.example.com";
        service.SaveOperatorEdit(s);
        var file = SiteFile("AB1");
        var reads = 0;
        FileStream? hold = null;
        SiteSettingsSplit.ReadHook = path =>
        {
            if (string.Equals(path, file, StringComparison.OrdinalIgnoreCase) && ++reads == atRead) hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        };
        try
        {
            var loaded = service.Load();

            Assert.True(service.IsFileUnreadable || loaded.DiscoverySqlServer == "sql2.ab1.example.com",
                $"The load gave the SQL Server '{loaded.DiscoverySqlServer}' and no read problem.");
        }
        finally
        {
            SiteSettingsSplit.ReadHook = null;
            hold?.Dispose();
        }
    }

    // ---- the site settings file that is absent for a moment, and the global file that is absent (Q-186 review) ----------

    /// <summary>A site with another account, as the operator saved it; a stored password is a protected value of the site, here a stand-in text.</summary>
    private static SettingsService WithAccount(bool storedPassword)
    {
        var service = new SettingsService();
        FirstSave(service);
        var s = service.Load();
        s.SiteDatabaseSignIn = new SiteDatabaseSignInSettings { Account = "SqlLogin", UserName = "apd_reader" };
        s.DiscoverySqlDatabase = "CM_AB1";
        if (storedPassword) s.SiteDatabasePasswordsProtected = new Dictionary<string, string> { [SiteContext.ActiveFolderName!] = "AAAA" };
        service.SaveOperatorEdit(s);
        return service;
    }

    [Fact]
    public void ASiteFileThatAWriterReplacesThroughASideFileIsWaitedFor()
    {
        using var scope = SiteContext.Scope(null);
        var service = WithAccount(storedPassword: true);
        var file = SiteFile("AB1");
        var side = $"{file}.{Guid.NewGuid():N}.tmp";
        File.Move(file, side);
        // A writer has just written its side file.
        File.SetLastWriteTimeUtc(side, DateTime.UtcNow);
        var reads = 0;
        SiteSettingsSplit.ReadHook = path =>
        {
            // The first read finds the name absent; the replace ends before the second.
            if (string.Equals(path, file, StringComparison.OrdinalIgnoreCase) && ++reads == 2) File.Move(side, file);
        };
        try
        {
            var loaded = service.Load();

            Assert.Null(loaded.ReadProblem);
            Assert.Equal("SqlLogin", loaded.SiteDatabaseSignIn?.Account);
            Assert.Equal("apd_reader", loaded.SiteDatabaseSignIn?.UserName);
        }
        finally { SiteSettingsSplit.ReadHook = null; }
    }

    /// <summary>A site folder that a site was just created in: site.json only.</summary>
    private static void EmptyTheSiteFolder(string settingsFile)
    {
        var folder = Path.GetDirectoryName(settingsFile)!;
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList())
            if (!Path.GetFileName(f).StartsWith("site.json", StringComparison.OrdinalIgnoreCase)) File.Delete(f);
    }

    [Fact]
    public async Task AUsedSiteThatLostItsSettingsFileWhileAPasswordIsStoredForItIsRefusedAndTheSignedInAccountIsNotUsed()
    {
        using var scope = SiteContext.Scope(null);
        var service = WithAccount(storedPassword: true);
        var file = SiteFile("AB1");
        File.Delete(file);
        // The folder still holds the state of the site that was used.
        Assert.True(Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*", SearchOption.AllDirectories).Any(f => !f.EndsWith("site.json", StringComparison.OrdinalIgnoreCase)));

        var loaded = service.Load();

        Assert.Contains("is missing", loaded.ReadProblem);
        Assert.True(service.IsFileUnreadable);
        var requests = new List<DiscoveryRequest>();
        var scan = await Runner(service, requests.Add).ScanAsync(CancellationToken.None);
        Assert.Empty(requests);
        Assert.False(scan.Ok);
    }

    [Fact]
    public void AUsedSiteThatLostItsSettingsFileWithNoPasswordStoredForItIsNotRefused()
    {
        using var scope = SiteContext.Scope(null);
        var service = WithAccount(storedPassword: false);
        File.Delete(SiteFile("AB1"));

        var loaded = service.Load();

        Assert.Null(loaded.ReadProblem);
        Assert.False(service.IsFileUnreadable);
    }

    [Fact]
    public async Task ASiteFileThatStaysAbsentWhileACopyOfItNamesAnotherAccountStopsEverySiteDatabaseConnection()
    {
        using var scope = SiteContext.Scope(null);
        var service = WithAccount(storedPassword: true);
        // A writer ended after it moved the old text aside: the copy is the only place that shows the account.
        var file = SiteFile("AB1");
        var side = $"{file}.{Guid.NewGuid():N}.bak";
        File.Move(file, side);
        File.SetLastWriteTimeUtc(side, DateTime.UtcNow - TimeSpan.FromMinutes(5));

        var loaded = service.Load();

        Assert.Contains("is missing", loaded.ReadProblem);
        Assert.True(service.IsFileUnreadable);
        var requests = new List<DiscoveryRequest>();
        var scan = await Runner(service, requests.Add).ScanAsync(CancellationToken.None);
        Assert.Empty(requests);
        Assert.False(scan.Ok);
        Assert.Contains("The settings cannot be read", scan.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASiteThatWasAddedAgainHasNoSettingsFileAndIsNotRefusedAndNoLoadWaits(bool storedPassword)
    {
        using var scope = SiteContext.Scope(null);
        // The global file keeps the password of a site whose folder was deleted; the site was added again with the same code.
        var service = WithAccount(storedPassword);
        var file = SiteFile("AB1");
        EmptyTheSiteFolder(file);
        var reads = 0;
        SiteSettingsSplit.ReadHook = path => { if (string.Equals(path, file, StringComparison.OrdinalIgnoreCase)) reads++; };
        try
        {
            var loaded = service.Load();

            Assert.Null(loaded.ReadProblem);
            Assert.False(service.IsFileUnreadable);
            // One read: the load did not wait for a file that nothing replaces.
            Assert.Equal(1, reads);
        }
        finally { SiteSettingsSplit.ReadHook = null; }
        var requests = new List<DiscoveryRequest>();
        await Runner(service, requests.Add).ScanAsync(CancellationToken.None);
        Assert.NotEmpty(requests);
    }

    [Fact]
    public void AStaleSideFileDoesNotMakeALoadWaitForAnAbsentSiteFile()
    {
        using var scope = SiteContext.Scope(null);
        var service = WithAccount(storedPassword: false);
        var file = SiteFile("AB1");
        EmptyTheSiteFolder(file);
        var stale = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(stale, "{ ");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow - TimeSpan.FromMinutes(5));
        var reads = 0;
        SiteSettingsSplit.ReadHook = path => { if (string.Equals(path, file, StringComparison.OrdinalIgnoreCase)) reads++; };
        try
        {
            var loaded = service.Load();

            Assert.Null(loaded.ReadProblem);
            Assert.Equal(1, reads);
        }
        finally { SiteSettingsSplit.ReadHook = null; }
    }

    [Fact]
    public async Task WhenTheGlobalFileIsAbsentAndTheSiteFileHoldsAnotherAccountNoSiteDatabaseConnectionStarts()
    {
        using var scope = SiteContext.Scope(null);
        var service = WithAccount(storedPassword: false);
        File.Delete(SettingsService.SettingsPath);
        // The launcher supplies the site code, as it does for a start with no settings file.
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, "AB1");

        var loaded = service.Load();

        Assert.Contains("settings.json", loaded.ReadProblem);
        Assert.Contains("is missing", loaded.ReadProblem);
        var requests = new List<DiscoveryRequest>();
        var runner = Runner(service, requests.Add);
        var scan = await runner.ScanAsync(CancellationToken.None);
        var test = await runner.TestConnectionAsync(loaded, CancellationToken.None);
        Assert.Empty(requests);
        Assert.All(new[] { scan, test }, o =>
        {
            Assert.False(o.Ok);
            Assert.Contains("The settings cannot be read", o.Message);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMissingGlobalFileIsNoProblemForANewUserOrASiteWithTheSignedInAccount(bool noSiteFile)
    {
        using var scope = SiteContext.Scope(null);
        var service = new SettingsService();
        FirstSave(service);
        // The site file of a site with the signed-in account holds no account; the new user has no site file and no global file.
        if (noSiteFile) File.Delete(SiteFile("AB1"));
        File.Delete(SettingsService.SettingsPath);
        Environment.SetEnvironmentVariable(SettingsService.LauncherSiteCodeVariable, "AB1");

        var loaded = service.Load();

        Assert.Null(loaded.ReadProblem);
    }
}
