using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Supersedence;
using ApplicationPackagerUI.Models;
using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The supersedence redesign: the older version is found by title and publisher (no marker in the keywords), the confirmation has
/// three answers and a remembered one for one run, the setting is per application with a default, and the version in the title is
/// locked on while supersedence is on.
/// </summary>
public sealed class SupersedenceRedesignTests
{
    private static StageManifest Manifest(string name, string version, string publisher = "Vendor", string id = "catalog:vendor-app") => new()
    {
        AppName = name, SoftwareVersion = version, Publisher = publisher, ApplicationId = id
    };

    // ---- the key of the lookup ----

    [Fact]
    public void TheKeyIsTheTitleWithoutTheVersionAndThePublisher()
    {
        var key = SupersedenceKey.For(Manifest("Vendor App 2.0.1 (x64)", "2.0.1"));

        Assert.Equal(new SupersedenceKey("Vendor App (x64)", "Vendor", "x64"), key);
    }

    [Theory]
    [InlineData("Everything (x64) - 1.4.1.1032", "Everything (x64)", "Everything (x64) - 1.4.0.1000", true)]
    [InlineData("WizTree (x64) - 4.34", "WizTree (x64)", "WizTree (x64) - 4.30", true)]
    [InlineData("7-Zip - 26.06", "7-Zip", "7-Zip - 25.01 (x64)", true)]
    [InlineData("7-Zip - 26.06", "7-Zip", "7-Zip Extensions - 1.0", false)]
    public void TheKeyFindsTheOlderTitleByTheRuleOfCheckConfigMgr(string newName, string expectedBase, string olderTitle, bool found)
    {
        var key = SupersedenceKey.For(Manifest(newName, newName[(newName.LastIndexOf(' ') + 1)..]));

        Assert.Equal(expectedBase, key!.BaseTitle);
        Assert.Equal(found, MecmApplicationTitleRule.Matches(key.BaseTitle, olderTitle));
    }

    [Fact]
    public void TheKeyOfAReleaseNamedByItsMonthFindsTheReleaseOfAnEarlierMonth()
    {
        var key = SupersedenceKey.For(Manifest("Microsoft Azure PowerShell - December 2026", "17.1.0.41426"));

        Assert.Equal("Microsoft Azure PowerShell", key!.BaseTitle);
        Assert.True(MecmApplicationTitleRule.Matches(key.BaseTitle, "Microsoft Azure PowerShell - November 2026"));
        Assert.False(MecmApplicationTitleRule.Matches(key.BaseTitle, "Microsoft Azure CLI - November 2026"));
    }

    [Fact]
    public void TheKeyOfAFallbackTitleFindsTheOlderReleaseAndItsVersion()
    {
        // The name of a definition without AppName is "Application - version (Architecture)".
        var key = SupersedenceKey.For(Manifest("AxCrypt - 3.1.42.0 (x64)", "3.1.42.0"));

        Assert.Equal("AxCrypt (x64)", key!.BaseTitle);
        Assert.True(MecmApplicationTitleRule.Matches(key.BaseTitle, "AxCrypt - 3.1.41.0 (x64)"));
        Assert.Equal("3.1.41.0", IntuneTitleVersion.Read("AxCrypt - 3.1.41.0 (x64)", key.BaseTitle));
    }

    /// <summary>The shipped definitions whose AppName fixes the form of the name, with the shape of the versions that their payloads carry.</summary>
    public static TheoryData<string, string, string, string, string> FixedNameDefinitions => new()
    {
        { "arduinoide.json", "2.3.6", "2.3.6", "2.3.5", "2.3.5" },
        { "awssamcli.json", "1.140.0", "1.140.0.0", "1.139.0", "1.139.0.0" },
        { "bruno.json", "4.4.0", "4.4.0.0", "4.3.0", "4.3.0.0" },
        { "chrome-x64.json", "131.0.6778.86", "131.0.6778.86", "131.0.6778.69", "131.0.6778.69" },
        { "drawio.json", "28.0.6", "28.0.6", "28.0.5", "28.0.5" },
        { "everything.json", "1.4.1.1032", "1.4.1.1032", "1.4.1.1030", "1.4.1.1030" },
        { "inkscape.json", "1.4.4", "1.4.4", "1.4.3", "1.4.3" },
        { "libreoffice.json", "26.2.0", "26.2.0.3", "25.8.4", "25.8.4.2" },
        { "mremoteng.json", "1.77.3", "1.77.3.0", "1.77.2", "1.77.2.0" },
        { "teamviewer.json", "15.60.5", "15.60.5.0", "15.60.4", "15.60.4.0" },
        { "vim.json", "9.2.1491", "9.2.1491.0", "9.2.1480", "9.2.1480.0" },
        { "azurepowershell.json", "17.1.0", "17.1.0.41426", "16.0.0", "16.0.0.40000" },
        { "msodbcsql18.json", "18.7.1.1", "18.7.1.1", "18.6.1.1", "18.6.1.1" },
        { "keepass.json", "2.62", "2.62.0", "2.61", "2.61.0" }
    };

    [Theory]
    [MemberData(nameof(FixedNameDefinitions))]
    public void TheKeyOfADefinitionWithAFixedNameLeavesEveryVersionTextOutAndFindsTheEarlierReleasesAndTitles(
        string file, string scraped, string payloadVersion, string olderScraped, string olderPayloadVersion)
    {
        var def = DefinitionFixture.Load(file);
        StageTokens Tokens(string version, string payload) => new()
        {
            Version = version, ProductVersion = payload, ProductName = DefinitionFixture.MsiProductName(def, payload)
        };
        StageManifest Staged(string version, string payload)
        {
            var tokens = Tokens(version, payload);
            var identity = StagingService.ResolveStageIdentity(def, version, def.Vendor, null, null, tokens);
            return new StageManifest
            {
                AppName = identity.AppName, SoftwareVersion = version, Publisher = identity.Publisher, Architecture = "x64",
                EarlierNames = def.EarlierNames, NameVersions = tokens.NameVersions(def.AppName, identity.AppName)
            };
        }

        var current = Staged(scraped, payloadVersion);
        var older = Staged(olderScraped, olderPayloadVersion);
        var key = SupersedenceKey.For(current);

        Assert.NotNull(key);
        foreach (var text in new[] { scraped, payloadVersion, olderScraped })
            Assert.DoesNotContain(text, key!.BaseTitle);
        // The names that an earlier release of the definition created: the same form with the older versions, and the name that a
        // definition without AppName makes ("Application - version (Architecture)").
        var titles = new[] { older.AppName, TitleNaming.FallbackAppName(def, olderScraped) }
            .Where(title => !string.Equals(title, current.AppName, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        Assert.NotEmpty(titles);
        foreach (var title in titles)
            Assert.True(key!.BaseTitleFinding(title) is not null, $"{file}: the key '{key.BaseTitle}' does not find '{title}'");
        var applications = titles.Select((title, index) => new LineApplication(
            "CI" + index, title, olderScraped, false, [new LineDeploymentType("DT" + index, title)], current.Publisher)).ToList();
        var chosen = SupersedenceLookup.Choose(applications, current.AppName, scraped, key);
        Assert.True(chosen.Old is not null, $"{file}: {chosen.Summary}");
    }

    [Theory]
    [InlineData("vim.json", "9.2.1491", "9.2.1491.0", "Vim - 9.2.1480 (x64)")]
    [InlineData("vim.json", "9.2.1491", "9.2.1491.0", "Vim 9.1 (x64)")]
    [InlineData("bruno.json", "4.4.0", "4.4.0.0", "Bruno - 4.3.0 (x64)")]
    [InlineData("bruno.json", "4.4.0", "4.4.0.0", "Bruno 4.3.0.0")]
    public void TheKeyOfVimAndBrunoFindsTheTitlesThatEarlierReleasesPublished(string file, string scraped, string payloadVersion, string olderTitle)
    {
        var def = DefinitionFixture.Load(file);
        var tokens = new StageTokens { Version = scraped, ProductVersion = payloadVersion };
        var identity = StagingService.ResolveStageIdentity(def, scraped, def.Vendor, null, null, tokens);
        var key = SupersedenceKey.For(new StageManifest
        {
            AppName = identity.AppName, SoftwareVersion = scraped, Publisher = identity.Publisher, Architecture = "x64",
            NameVersions = tokens.NameVersions(def.AppName, identity.AppName)
        });

        Assert.Equal(file == "vim.json" ? "Vim (x64)" : "Bruno", key!.BaseTitle);
        Assert.NotNull(key.BaseTitleFinding(olderTitle));
    }

    [Fact]
    public void TheKeyOfAnAzurePowerShellReleaseFindsTheNamesThatEarlierAPDReleasesPublished()
    {
        var def = DefinitionFixture.Load("azurepowershell.json");
        var tokens = new StageTokens { Version = "17.1.0", ProductVersion = "17.1.0.41426", ProductName = "Microsoft Azure PowerShell - December 2026" };
        var identity = StagingService.ResolveStageIdentity(def, "17.1.0", def.Vendor, null, null, tokens);
        var key = SupersedenceKey.For(new StageManifest
        {
            AppName = identity.AppName, SoftwareVersion = "17.1.0", Publisher = identity.Publisher, Architecture = "x64", EarlierNames = def.EarlierNames
        })!;
        string[] published =
        [
            "Azure PowerShell (Az module, x64) - 16.0.0 (x64)",
            "Azure PowerShell (Az module, x64) - 16.0.0",
            "Azure PowerShell - 16.1.0 (x64)",
            "Azure PowerShell 16.1.0",
            "Microsoft Azure PowerShell - November 2026"
        ];

        Assert.Equal("Microsoft Azure PowerShell", key.BaseTitle);
        foreach (var title in published) Assert.True(key.BaseTitleFinding(title) is not null, title);
        Assert.Null(key.BaseTitleFinding("Microsoft Azure CLI - 2.70.0"));
        Assert.Null(key.BaseTitleFinding("Azure PowerShell Tools - 1.0.0"));
        var applications = published.Select((title, index) => new LineApplication(
            "CI" + index, title, "16.0.0", false, [new LineDeploymentType("DT" + index, title)], "Microsoft")).ToList();
        Assert.NotNull(SupersedenceLookup.Choose(applications, identity.AppName, "17.1.0", key).Old);
        var script = SupersedenceScripts.BuildLookupScript("MCM", null, key, identity.AppName);
        Assert.Contains("$earlierTitles = @('Azure PowerShell (Az module, x64)', 'Azure PowerShell')", script);
        Assert.Contains("Test-MecmApplicationTitle $_ $candidateTitle", script);
    }

    [Theory]
    [InlineData("Azure PowerShell (Az module, x64) - 16.0.0", "16.0.0")]
    [InlineData("Azure PowerShell (Az module, x64) - 16.0.0 (x64)", "16.0.0")]
    [InlineData("Azure PowerShell - 16.1.0 (x64)", "16.1.0")]
    [InlineData("Azure PowerShell 16.1.0", "16.1.0")]
    public void TheVersionOfAnIntuneAppPublishedUnderAnEarlierNameCanBeRead(string title, string expected)
    {
        var def = DefinitionFixture.Load("azurepowershell.json");
        var key = SupersedenceKey.For(new StageManifest
        {
            AppName = "Microsoft Azure PowerShell - December 2026", SoftwareVersion = "17.1.0", Publisher = "Microsoft", Architecture = "x64", EarlierNames = def.EarlierNames
        })!;

        var found = key.BaseTitleFinding(title);

        Assert.NotNull(found);
        Assert.Equal(expected, IntuneTitleVersion.Read(title, found!));
    }

    [Fact]
    public void TheNameVersionsAreReadFromTheNameTheManifestHolds()
    {
        var def = DefinitionFixture.Load("vim.json");
        var tokens = new StageTokens { Version = "9.2.1491", ProductVersion = "9.2.1491.0" };

        Assert.Equal(["9.2"], tokens.NameVersions(def.AppName, "Vim 9.2 (x64)"));
        // A stage with several deployment types holds the CMName, which carries no version: nothing is left to strip.
        Assert.Null(tokens.NameVersions(def.AppName, "Vim"));
    }

    [Fact]
    public void ATitleThatIsOnlyItsVersionHasNoKey() =>
        Assert.Null(SupersedenceKey.For(Manifest("2.0.1", "2.0.1")));

    [Fact]
    public void TheLookupScriptWritesNothingToTheSiteAndUsesTheTitleRuleOfCheckConfigMgr()
    {
        var script = SupersedenceScripts.BuildLookupScript("MCM", null, new SupersedenceKey("Vendor App", "Vendor"), "Vendor App - 2.0");

        Assert.Contains("function Test-MecmApplicationTitle", script);
        Assert.Contains("Test-MecmApplicationTitle $baseTitle", script);
        Assert.DoesNotContain("$publisher =", script);
        Assert.DoesNotContain("Set-CMApplication", script);
        Assert.DoesNotContain("APD-Line", script);
    }

    [Fact]
    public void TheMarkerIsNotWrittenByAPublishScript()
    {
        var manifest = new StageManifest
        {
            AppName = "Vendor App", Publisher = "Vendor", SoftwareVersion = "1.0",
            Detection = new StageDetection { Type = "RegistryKey", RegistryKeyRelative = @"SOFTWARE\Vendor" }
        };

        var script = MecmTarget.BuildPackageScript(manifest, "Vendor App", @"\\server\share\App", "P01", "c", 15, 30);

        Assert.DoesNotContain("APD-Line", script);
        Assert.DoesNotContain("Identity marker", script);
    }

    [Fact]
    public void ThePlannerGivesTheKeyToEachTargetAndTheIntuneModeToIntuneOnly()
    {
        var manifest = Manifest("Vendor App - 2.0", "2.0");
        var settings = new SupersedenceSettings { Mode = "Replace" };

        var configMgr = SupersedencePlanner.Plan(manifest, settings, null, true, false, _ => null);
        var intune = SupersedencePlanner.Plan(manifest, settings, null, false, true, _ => null);

        Assert.Equal(new SupersedenceKey("Vendor App", "Vendor", "x64"), configMgr.Key);
        Assert.Equal(configMgr.Key, intune.Key);
        Assert.Equal(SupersedenceMode.Replace, intune.IntuneMode);
        Assert.Equal(SupersedenceMode.Off, configMgr.IntuneMode);
        Assert.Null(SupersedencePlanner.Plan(manifest, settings, null, false, false, _ => null).Key);
    }

    // ---- the confirmation ----

    private static SupersedencePrompt Prompt(string title = "Vendor App - 2.0") => new(title, "2.0", "Vendor App - 1.0", "1.0", false);

    [Theory]
    [InlineData(SupersedenceAnswer.Yes)]
    [InlineData(SupersedenceAnswer.Skip)]
    public async Task YesAndSkipAreReturnedAsGiven(SupersedenceAnswer answer)
    {
        var confirmer = SupersedenceConfirmer.Fixed(answer);

        Assert.Equal(answer, await confirmer.ConfirmAsync(Prompt()));
        Assert.False(confirmer.Declined);
    }

    [Fact]
    public async Task NoStopsTheRunAndEveryLaterAnswerIsNo()
    {
        var stops = 0;
        var asked = 0;
        var confirmer = new SupersedenceConfirmer(_ => { asked++; return Task.FromResult(new SupersedenceDecision(SupersedenceAnswer.No, false)); }, () => stops++);

        Assert.Equal(SupersedenceAnswer.No, await confirmer.ConfirmAsync(Prompt()));
        Assert.Equal(SupersedenceAnswer.No, await confirmer.ConfirmAsync(Prompt("Other - 1.0")));

        Assert.True(confirmer.Declined);
        Assert.Equal(1, stops);
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task RememberAppliesTheAnswerToTheOtherApplicationsOfTheRunAndAsksNoMore()
    {
        var asked = 0;
        var confirmer = new SupersedenceConfirmer(_ => { asked++; return Task.FromResult(new SupersedenceDecision(SupersedenceAnswer.Skip, true)); });

        Assert.Equal(SupersedenceAnswer.Skip, await confirmer.ConfirmAsync(Prompt()));
        Assert.Equal(SupersedenceAnswer.Skip, await confirmer.ConfirmAsync(Prompt("Other - 2.0")));
        Assert.Equal(SupersedenceAnswer.Skip, await confirmer.ConfirmAsync(Prompt("Third - 3.0")));

        Assert.Equal(1, asked);
        Assert.Equal(SupersedenceAnswer.Skip, confirmer.Remembered);
    }

    [Fact]
    public async Task AnAnswerWithoutRememberIsAskedAgainForTheNextApplication()
    {
        var asked = 0;
        var confirmer = new SupersedenceConfirmer(_ => { asked++; return Task.FromResult(new SupersedenceDecision(SupersedenceAnswer.Yes, false)); });

        await confirmer.ConfirmAsync(Prompt());
        await confirmer.ConfirmAsync(Prompt("Other - 2.0"));

        Assert.Equal(2, asked);
        Assert.Null(confirmer.Remembered);
    }

    [Fact]
    public async Task ARunWithNoOneToAskAnswersSkip() =>
        Assert.Equal(SupersedenceAnswer.Skip, await new SupersedenceConfirmer(null).ConfirmAsync(Prompt()));

    // ---- the setting of an application ----

    [Fact]
    public void SupersedenceIsOffForEveryApplicationUntilItIsChosen()
    {
        var settings = new SupersedenceSettings();

        Assert.Equal(SupersedenceMode.Off, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:a"));
        Assert.False(SupersedenceSettingsEditor.LocksVersionInTitle(settings, "catalog:a"));
    }

    [Fact]
    public void AnOverrideTurnsItOnForOneApplicationOnly()
    {
        var settings = new SupersedenceSettings();

        SupersedenceSettingsEditor.SetApplication(settings, "catalog:a", SupersedenceMode.Replace);

        Assert.Equal(SupersedenceMode.Replace, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:a"));
        Assert.Equal(SupersedenceMode.Off, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:b"));
        Assert.Equal("Replace", settings.TitleOverrides["catalog:a"].Mode);
    }

    [Fact]
    public void AModeEqualToTheDefaultClearsTheOverride()
    {
        var settings = new SupersedenceSettings();
        SupersedenceSettingsEditor.SetApplication(settings, "catalog:a", SupersedenceMode.Replace);

        SupersedenceSettingsEditor.SetApplication(settings, "catalog:a", SupersedenceMode.Off);

        Assert.Empty(settings.TitleOverrides);
    }

    [Fact]
    public void AnApplicationCanBeSwitchedOffWhileTheDefaultIsOn()
    {
        var settings = new SupersedenceSettings { Mode = "Replace" };

        SupersedenceSettingsEditor.SetApplication(settings, "catalog:a", SupersedenceMode.Off);

        Assert.Equal(SupersedenceMode.Off, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:a"));
        Assert.Equal(SupersedenceMode.Replace, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:b"));
    }

    [Fact]
    public void SelectedApplicationsGetTheirOwnOverrideAndTheDefaultStaysOff()
    {
        var settings = new SupersedenceSettings();

        var changed = SupersedenceSettingsEditor.SetSelected(settings, ["catalog:a", "catalog:b", null], SupersedenceMode.ReplaceAndUninstall);

        Assert.Equal(2, changed);
        Assert.Equal("Off", settings.Mode);
        Assert.Equal(SupersedenceMode.ReplaceAndUninstall, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:b"));
        Assert.Equal(SupersedenceMode.Off, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:c"));
    }

    [Fact]
    public void AllApplicationsSetsTheDefaultAndClearsTheSingleOverridesButKeepsTheirVersionRule()
    {
        var settings = new SupersedenceSettings();
        settings.TitleOverrides["catalog:a"] = new TitleSupersedenceOverride { Mode = "Off" };
        settings.TitleOverrides["catalog:b"] = new TitleSupersedenceOverride { Mode = "Replace", VersionRule = "Exact" };

        SupersedenceSettingsEditor.SetAll(settings, SupersedenceMode.Replace);

        Assert.Equal("Replace", settings.Mode);
        Assert.False(settings.TitleOverrides.ContainsKey("catalog:a"));
        Assert.Null(settings.TitleOverrides["catalog:b"].Mode);
        Assert.Equal("Exact", settings.TitleOverrides["catalog:b"].VersionRule);
        Assert.Equal(SupersedenceMode.Replace, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:a"));
    }

    [Fact]
    public void NoApplicationsTurnsEveryApplicationOff()
    {
        var settings = new SupersedenceSettings { Mode = "Replace" };
        SupersedenceSettingsEditor.SetApplication(settings, "catalog:a", SupersedenceMode.ReplaceAndUninstall);

        SupersedenceSettingsEditor.SetAll(settings, SupersedenceMode.Off);

        Assert.Equal("Off", settings.Mode);
        Assert.Equal(SupersedenceMode.Off, SupersedenceSettingsEditor.EffectiveMode(settings, "catalog:a"));
        Assert.Empty(settings.TitleOverrides);
    }

    [Fact]
    public void AnApplicationWithoutAnIdentifierCannotHaveAnOverride()
    {
        var settings = new SupersedenceSettings();

        Assert.False(SupersedenceSettingsEditor.SetApplication(settings, "", SupersedenceMode.Replace));
        Assert.Empty(settings.TitleOverrides);
    }

    // ---- the version in the title ----

    private static AppSettings Settings(SupersedenceSettings supersedence) => new() { Supersedence = supersedence };

    [Fact]
    public void TheTitleKeepsItsModeWhileSupersedenceIsOff()
    {
        var title = PackagerExecutionService.RunApplicationTitle(Manifest("Vendor App 2.0", "2.0"), "NoVersion", Settings(new()), "catalog:vendor-app");

        Assert.DoesNotContain("2.0", title);
    }

    [Fact]
    public void TheVersionIsForcedIntoTheTitleWhileSupersedenceIsOnWhateverTheTitleModeSays()
    {
        var supersedence = new SupersedenceSettings();
        SupersedenceSettingsEditor.SetApplication(supersedence, "catalog:vendor-app", SupersedenceMode.Replace);

        var title = PackagerExecutionService.RunApplicationTitle(Manifest("Vendor App", "2.0"), "NoVersion", Settings(supersedence), "catalog:vendor-app");

        Assert.Contains("2.0", title);
    }

    [Fact]
    public void AnotherApplicationIsNotLockedByTheOverrideOfThisOne()
    {
        var supersedence = new SupersedenceSettings();
        SupersedenceSettingsEditor.SetApplication(supersedence, "catalog:vendor-app", SupersedenceMode.Replace);

        var title = PackagerExecutionService.RunApplicationTitle(Manifest("Other App", "2.0", "Vendor", "catalog:other"), "NoVersion", Settings(supersedence), "catalog:other");

        Assert.DoesNotContain("2.0", title);
    }

    [Fact]
    public void TheCommandLineModeLocksTheTitleToo()
    {
        var title = PackagerExecutionService.RunApplicationTitle(
            Manifest("Vendor App", "2.0"), "NoVersion", Settings(new()), "catalog:vendor-app", new SupersedenceCommandLine(null, "replace"));

        Assert.Contains("2.0", title);
    }
}
