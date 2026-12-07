using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.ConfigMgrSession;
using ApplicationPackagerEngine.Tests.SiteHygiene;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Keys of the site settings file that the PowerShell app and this app both read and write. DistributionOverrides: the PowerShell app
/// writes the container Apps ({"Apps":{}} when it holds nothing), which is no application. Each test has its own data root. Site codes
/// are fictional (AB1); hosts are under example.com.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SiteSharedKeysTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-shared-keys-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _saved = [];

    public SiteSharedKeysTests()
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

    private static string SiteFile => Path.Combine(SiteDataPaths.GetSiteFolder("AB1"), "settings.json");

    /// <summary>A saved site AB1, then the site file with the given DistributionOverrides text.</summary>
    private SettingsService SiteWith(string distributionOverrides)
    {
        var service = new SettingsService();
        var s = service.Load();
        s.SiteCode = "AB1";
        s.ProviderMachine = "cm.ab1.example.com";
        service.SaveOperatorEdit(s);
        var site = (JsonObject)JsonNode.Parse(File.ReadAllText(SiteFile))!;
        site["DistributionOverrides"] = JsonNode.Parse(distributionOverrides);
        File.WriteAllText(SiteFile, site.ToJsonString());
        return service;
    }

    private static JsonObject ReadSite() => (JsonObject)JsonNode.Parse(File.ReadAllText(SiteFile))!;

    private const string DesktopEntry = "\"catalog:0123456789abcdef\": { \"DpGroupName\": \"Desktop DPG\", \"TestCollectionName\": \"Desktop test\" }";

    [Fact]
    public void AnExistingFileWithAnEmptyAppsContainerShowsNoApplicationNamedApps()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "Apps": {} }""");

        var loaded = service.Load();

        Assert.Empty(loaded.DistributionOverrides);
    }

    [Theory]
    [InlineData("Apps")]
    [InlineData("apps")]
    [InlineData("APPS")]
    public void TheContainerOfThePowerShellAppIsNoApplicationAndTheOtherEntriesAreRead(string name)
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith($$"""{ "{{name}}": { "package-example": { "DpGroup": "Edge DPs", "TestCollection": "" } }, {{DesktopEntry}} }""");

        var loaded = service.Load();

        Assert.Equal(["catalog:0123456789abcdef"], loaded.DistributionOverrides.Keys);
        Assert.Equal("Desktop DPG", loaded.DistributionOverrides["catalog:0123456789abcdef"].DpGroupName);
        Assert.Equal("Desktop test", loaded.DistributionOverrides["catalog:0123456789abcdef"].TestCollectionName);
    }

    [Fact]
    public void AnApplicationNamedAppsThatAnEarlierReleaseWroteIsNotReadAndIsNotWrittenAgain()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "Apps": { "DpGroupName": "", "TestCollectionName": "" } }""");

        var loaded = service.Load();
        Assert.Empty(loaded.DistributionOverrides);
        service.SaveOperatorEdit(loaded);

        var written = ReadSite()["DistributionOverrides"]!.AsObject();
        Assert.False(written.ContainsKey("Apps"));
        Assert.Empty(written);
    }

    [Fact]
    public void ASaveKeepsTheEntriesOfThePowerShellAppAndTheApplicationsOfThisApp()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith($$"""{ "Apps": { "package-example": { "DpGroup": "Edge DPs", "TestCollection": "" } }, {{DesktopEntry}} }""");

        var loaded = service.Load();
        loaded.DistributionOverrides["catalog:fedcba9876543210"] = new ApplicationDistribution { DpGroupName = "Second DPG" };
        service.SaveOperatorEdit(loaded);

        var written = ReadSite()["DistributionOverrides"]!.AsObject();
        Assert.Equal("Edge DPs", (string?)written["Apps"]!["package-example"]!["DpGroup"]);
        Assert.Equal("Desktop DPG", (string?)written["catalog:0123456789abcdef"]!["DpGroupName"]);
        Assert.Equal("Second DPG", (string?)written["catalog:fedcba9876543210"]!["DpGroupName"]);
        Assert.Equal(3, written.Count);
        Assert.Equal(["catalog:0123456789abcdef", "catalog:fedcba9876543210"], service.Load().DistributionOverrides.Keys.Order());
    }

    [Fact]
    public void ASaveWritesNoEmptyAppsContainer()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "Apps": {} }""");

        service.SaveOperatorEdit(service.Load());

        Assert.False(ReadSite()["DistributionOverrides"]!.AsObject().ContainsKey("Apps"));
    }

    [Fact]
    public void TheSingleSiteLayoutReadsAFileWithTheContainerToo()
    {
        using var scope = SiteContext.Scope(null);
        File.WriteAllText(SettingsService.SettingsPath, $$"""{ "DistributionOverrides": { "Apps": {}, {{DesktopEntry}} } }""");

        var loaded = new SettingsService().Load();

        Assert.Equal(["catalog:0123456789abcdef"], loaded.DistributionOverrides.Keys);
    }

    [Fact]
    public void ANullEntryIsNoApplicationEither()
    {
        using var scope = SiteContext.Scope(null);
        File.WriteAllText(SettingsService.SettingsPath, """{ "DistributionOverrides": { "catalog:0123456789abcdef": null, "Apps": null } }""");

        Assert.Empty(new SettingsService().Load().DistributionOverrides);
    }

    [Fact]
    public void TheOverlayAndTheSplitHandleTheContainerWithoutAService()
    {
        var global = new JsonObject();
        var site = (JsonObject)JsonNode.Parse($$"""{ "DistributionOverrides": { "Apps": { "package-example": { "DpGroup": "G" } }, {{DesktopEntry}} } }""")!;

        var overlaid = SiteSettingsSplit.Overlay(global, site, null, "AB1", null);
        Assert.Equal(["catalog:0123456789abcdef"], overlaid["DistributionOverrides"]!.AsObject().Select(p => p.Key));

        var full = (JsonObject)JsonNode.Parse("""{ "DistributionOverrides": { "Apps": { "DpGroupName": "", "TestCollectionName": "" }, "catalog:a": { "DpGroupName": "A" } } }""")!;
        var split = SiteSettingsSplit.Split(full, null, site);
        var written = split.Site["DistributionOverrides"]!.AsObject();
        Assert.Equal("G", (string?)written["Apps"]!["package-example"]!["DpGroup"]);
        Assert.Equal("A", (string?)written["catalog:a"]!["DpGroupName"]);
        Assert.False(written.ContainsKey("catalog:0123456789abcdef"));
        Assert.Equal(2, written.Count);
    }

    [Theory]
    [InlineData("""{ "DistributionOverrides": { "Apps": {} } }""")]
    [InlineData("""{ "DistributionOverrides": { "Apps": { "DpGroupName": "", "TestCollectionName": "" } } }""")]
    [InlineData("""{ "DistributionOverrides": { "Apps": null } }""")]
    [InlineData("""{ "Wsus": {} }""")]
    public void TheSplitKeepsNoContainerThatHoldsNoEntryOfThePowerShellApp(string existingSite)
    {
        var full = (JsonObject)JsonNode.Parse("""{ "DistributionOverrides": { "catalog:a": { "DpGroupName": "A" } } }""")!;

        var split = SiteSettingsSplit.Split(full, null, (JsonObject)JsonNode.Parse(existingSite)!);

        Assert.Equal(["catalog:a"], split.Site["DistributionOverrides"]!.AsObject().Select(p => p.Key));
    }
}
