using System.Reflection;
using System.Text.Json.Nodes;
using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Tests.SiteHygiene;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The PowerShell app writes ContentDistribution.DPGroupName; this app reads DpGroupName. A value under either spelling is read. When both
/// are present and differ, the spelling of this app wins and the value of the PowerShell app goes to the list of what both copies hold.
/// Each test has its own data root. Site codes are fictional (AB1); hosts are under example.com.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SiteSettingsSpellingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apkg-spelling-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _saved = [];

    public SiteSettingsSpellingTests()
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

    private static string SiteFolder => SiteDataPaths.GetSiteFolder("AB1");

    private static string SiteFile => Path.Combine(SiteFolder, "settings.json");

    private static string KeptList => Path.Combine(SiteFolder, SiteStartup.KeptListFileName);

    /// <summary>A saved site AB1, then the site file with the given ContentDistribution text.</summary>
    private static SettingsService SiteWith(string contentDistribution)
    {
        var service = new SettingsService();
        var s = service.Load();
        s.SiteCode = "AB1";
        s.ProviderMachine = "cm.ab1.example.com";
        service.SaveOperatorEdit(s);
        var site = (JsonObject)JsonNode.Parse(File.ReadAllText(SiteFile))!;
        site["ContentDistribution"] = JsonNode.Parse(contentDistribution);
        File.WriteAllText(SiteFile, site.ToJsonString());
        return service;
    }

    private static JsonObject Parse(string text) => (JsonObject)JsonNode.Parse(text)!;

    // ---- the rule on the JSON text ----

    [Fact]
    public void AValueUnderTheSpellingOfThePowerShellAppIsReadAsTheNameOfThisApp()
    {
        var settings = Parse("""{ "ContentDistribution": { "AutoDistribute": true, "DPGroupName": "PowerShell DPG" } }""");

        var differences = SiteSettingsSpelling.Normalize(settings);

        Assert.Empty(differences);
        var cd = settings["ContentDistribution"]!.AsObject();
        Assert.Equal("PowerShell DPG", (string?)cd["DpGroupName"]);
        Assert.False(cd.ContainsKey("DPGroupName"));
        Assert.True((bool?)cd["AutoDistribute"]);
    }

    [Theory]
    [InlineData("""{ "ContentDistribution": { "DPGroupName": "PowerShell DPG", "DpGroupName": "Desktop DPG" } }""")]
    [InlineData("""{ "ContentDistribution": { "DpGroupName": "Desktop DPG", "DPGroupName": "PowerShell DPG" } }""")]
    public void WhenBothSpellingsDifferTheNameOfThisAppWinsAndTheOtherValueIsReported(string json)
    {
        var settings = Parse(json);

        var differences = SiteSettingsSpelling.Normalize(settings);

        var cd = settings["ContentDistribution"]!.AsObject();
        Assert.Equal("Desktop DPG", (string?)cd["DpGroupName"]);
        Assert.False(cd.ContainsKey("DPGroupName"));
        var difference = Assert.Single(differences);
        Assert.Equal(new SiteSettingsSpelling.Difference("DpGroupName", "Desktop DPG", "PowerShell DPG"), difference);
    }

    [Fact]
    public void ADesktopValueThatIsEmptyStillWinsAndTheValueOfThePowerShellAppIsReported()
    {
        var settings = Parse("""{ "ContentDistribution": { "DPGroupName": "PowerShell DPG", "DpGroupName": "" } }""");

        var difference = Assert.Single(SiteSettingsSpelling.Normalize(settings));

        Assert.Equal("", (string?)settings["ContentDistribution"]!["DpGroupName"]);
        Assert.Equal("PowerShell DPG", difference.Other);
    }

    [Fact]
    public void TwoSpellingsWithTheSameValueAreOneValueAndNoDifference()
    {
        var settings = Parse("""{ "ContentDistribution": { "DPGroupName": "Same", "DpGroupName": "Same" } }""");

        Assert.Empty(SiteSettingsSpelling.Normalize(settings));
        Assert.Equal(["DpGroupName"], settings["ContentDistribution"]!.AsObject().Select(p => p.Key));
    }

    [Theory]
    [InlineData("dpgroupname", "DpGroupName")]
    [InlineData("DPGROUPNAME", "DpGroupName")]
    [InlineData("autodistribute", "AutoDistribute")]
    [InlineData("TestCollectionName", "TestCollectionName")]
    [InlineData("testcollectionname", "TestCollectionName")]
    [InlineData("VERIFYSHARECONTENT", "VerifyShareContent")]
    public void EveryNameOfTheSectionIsReadWhateverItsCase(string written, string expected)
    {
        var settings = Parse($$"""{ "ContentDistribution": { "{{written}}": "x" } }""");

        Assert.Empty(SiteSettingsSpelling.Normalize(settings));

        Assert.Equal(["" + expected], settings["ContentDistribution"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void ANameThatIsNotInTheSectionStaysAsItIsAndAFileWithoutTheSectionIsNotChanged()
    {
        var other = Parse("""{ "ContentDistribution": { "SomethingElse": 1, "dpgroupnames": 2 } }""");
        Assert.Empty(SiteSettingsSpelling.Normalize(other));
        Assert.Equal(["SomethingElse", "dpgroupnames"], other["ContentDistribution"]!.AsObject().Select(p => p.Key));

        var none = Parse("""{ "Wsus": {} }""");
        Assert.Empty(SiteSettingsSpelling.Normalize(none));
        Assert.Equal("""{"Wsus":{}}""", none.ToJsonString());

        var notAnObject = Parse("""{ "ContentDistribution": null }""");
        Assert.Empty(SiteSettingsSpelling.Normalize(notAnObject));
    }

    [Fact]
    public void TheNamesOfTheSectionAreTheNamesOfTheSettingsModel()
    {
        var model = typeof(ContentDistributionSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name);

        Assert.Equal(model.Order(StringComparer.Ordinal), SiteSettingsSpelling.ContentDistributionNames.Order(StringComparer.Ordinal));
    }

    // ---- the rule through the settings store ----

    [Fact]
    public void TheSettingsStoreReadsTheSpellingOfThePowerShellAppAndASaveWritesTheNameOfThisApp()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "AutoDistribute": true, "DPGroupName": "PowerShell DPG", "TestCollectionName": "PowerShell test" }""");

        var loaded = service.Load();

        Assert.Equal("PowerShell DPG", loaded.ContentDistribution.DpGroupName);
        Assert.Equal("PowerShell test", loaded.ContentDistribution.TestCollectionName);
        Assert.True(loaded.ContentDistribution.AutoDistribute);
        Assert.False(File.Exists(KeptList));
        service.SaveOperatorEdit(loaded);
        var written = Parse(File.ReadAllText(SiteFile))["ContentDistribution"]!.AsObject();
        Assert.Equal("PowerShell DPG", (string?)written["DpGroupName"]);
        Assert.False(written.ContainsKey("DPGroupName"));
    }

    [Fact]
    public void BothSpellingsWithTwoValuesGiveTheValueOfThisAppAndTheListHoldsTheOtherValueOnce()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "AutoDistribute": true, "DPGroupName": "PowerShell DPG", "DpGroupName": "Desktop DPG" }""");

        Assert.Equal("Desktop DPG", service.Load().ContentDistribution.DpGroupName);
        Assert.Equal("Desktop DPG", service.Load().ContentDistribution.DpGroupName);

        var list = File.ReadAllText(KeptList);
        Assert.Contains("PowerShell value: PowerShell DPG", list);
        Assert.Contains("In use now:       Desktop DPG", list);
        Assert.Contains("ContentDistribution.DpGroupName of ConfigMgr site AB1", list);
        Assert.Contains("distribution point group", list);
        Assert.DoesNotContain("DP group", list);
        Assert.Equal(1, CountOf(list, "PowerShell value: PowerShell DPG"));
        var notices = SiteDataNotices.Pending(SiteDataPaths.DataRoot).Where(n => n.Text.Contains("distribution point group", StringComparison.Ordinal)).ToList();
        var notice = Assert.Single(notices);
        Assert.Contains(KeptList, notice.Text);
        Assert.DoesNotContain("DP group", notice.Text);
    }

    [Fact]
    public void TheValueOfThePowerShellAppIsAddedToAListThatTheCopyOfTheEarlierDataWrote()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "DPGroupName": "PowerShell DPG", "DpGroupName": "Desktop DPG" }""");
        File.WriteAllText(KeptList, "Data that was not copied into ConfigMgr site AB1. Nothing was deleted.\r\n\r\nReason: another file\r\n");

        service.Load();

        var list = File.ReadAllText(KeptList);
        Assert.StartsWith("Data that was not copied into ConfigMgr site AB1.", list);
        Assert.Contains("Reason: another file", list);
        Assert.Contains("PowerShell value: PowerShell DPG", list);
    }

    [Fact]
    public void ASecondDifferenceIsReportedAfterTheFirstWasAnsweredByASave()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "DPGroupName": "PowerShell DPG", "DpGroupName": "Desktop DPG" }""");
        service.SaveOperatorEdit(service.Load());
        Assert.False(Parse(File.ReadAllText(SiteFile))["ContentDistribution"]!.AsObject().ContainsKey("DPGroupName"));

        var site = Parse(File.ReadAllText(SiteFile));
        site["ContentDistribution"]!["DPGroupName"] = "Later PowerShell DPG";
        File.WriteAllText(SiteFile, site.ToJsonString());
        service.Load();

        var list = File.ReadAllText(KeptList);
        Assert.Contains("PowerShell value: PowerShell DPG", list);
        Assert.Contains("PowerShell value: Later PowerShell DPG", list);
    }

    [Fact]
    public void TheSingleSiteLayoutReadsTheSpellingOfThePowerShellAppWithoutAList()
    {
        using var scope = SiteContext.Scope(null);
        File.WriteAllText(SettingsService.SettingsPath, """{ "ContentDistribution": { "DPGroupName": "PowerShell DPG", "DpGroupName": "Desktop DPG" } }""");

        var loaded = new SettingsService().Load();

        Assert.Equal("Desktop DPG", loaded.ContentDistribution.DpGroupName);
        Assert.False(File.Exists(KeptList));
    }

    [Fact]
    public void ADpGroupNameOfDesktopInsideDistributionOverridesIsNoSecondSpellingOfTheSite()
    {
        using var scope = SiteContext.Scope(null);
        var service = SiteWith("""{ "AutoDistribute": true, "DPGroupName": "Site DPG" }""");
        var site = Parse(File.ReadAllText(SiteFile));
        site["DistributionOverrides"] = JsonNode.Parse("""{ "catalog:0123456789abcdef": { "DpGroupName": "Desktop DPG", "TestCollectionName": "" } }""");
        File.WriteAllText(SiteFile, site.ToJsonString());

        var loaded = service.Load();

        Assert.Equal("Site DPG", loaded.ContentDistribution.DpGroupName);
        Assert.Equal("Desktop DPG", loaded.DistributionOverrides["catalog:0123456789abcdef"].DpGroupName);
        Assert.False(File.Exists(KeptList));
        var settings = Parse("""{ "ContentDistribution": { "DPGroupName": "Site DPG" }, "DistributionOverrides": { "a": { "DpGroupName": "Desktop DPG" } } }""");
        Assert.Empty(SiteSettingsSpelling.Normalize(settings));
        Assert.Equal("Desktop DPG", (string?)settings["DistributionOverrides"]!["a"]!["DpGroupName"]);
        Assert.Equal("Site DPG", (string?)settings["ContentDistribution"]!["DpGroupName"]);
    }

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}
