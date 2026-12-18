using ApplicationPackagerEngine.Models;
using ApplicationPackagerEngine.Scrapers;
using ApplicationPackagerEngine.Services;
using ApplicationPackagerEngine.Services.Supersedence;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// The version a stage records is the one the installed product reports, a Version rule is never greater than its payload,
/// and a version recorded in an earlier form still compares correctly.
/// </summary>
public sealed class InstalledVersionFormTests
{
    [Theory]
    [InlineData("21.0.13+10", "21.0.13.10")]
    [InlineData("21.0.13+100000002", "21.0.13.10002")]
    [InlineData("11.0.33+100000001", "11.0.33.10001")]
    [InlineData("8.0.514+1", "8.0.514.1")]
    [InlineData("11.0.29+7", "11.0.29.7")]
    [InlineData("21.0.13.1+5", "21.0.13.10005")]
    [InlineData("21.0.13.0.3+5", "21.0.13.0.3+5")]
    [InlineData("21.0.13", "21.0.13")]
    public void AJdkReleaseReadsAsItsWindowsInstallerWritesIt(string release, string expected)
    {
        Assert.Equal(expected, ScraperRegistry.JdkMsiVersion(release));
    }

    [Theory]
    [InlineData("temurin-jdk21-x64.json", "21.0.13+100000002.0.LTS", "21.0.13.10002")]
    [InlineData("temurin-jre25-x64.json", "25.0.5+100000002.0.LTS", "25.0.5.10002")]
    [InlineData("temurin-jdk17-x64.json", "17.0.21+10.0.LTS", "17.0.21.10")]
    [InlineData("temurin-jdk11-x86.json", "11.0.29+7", "11.0.29.7")]
    [InlineData("temurin-jdk8-x64.json", "8.0.514+1", "8.0.514.1")]
    [InlineData("liberica-jdk21.json", "21.0.13.1+5", "21.0.13.10005")]
    [InlineData("asperaconnect.json", "4.2.19.956", "4.2.19")]
    [InlineData("cloudflarewarp.json", "2026.9.4083.0", "26.9.4083.0")]
    public void TheDefinitionRecordsTheVersionOfTheInstalledProduct(string file, string scraped, string expected)
    {
        var transform = DefinitionFixture.Load(file).VersionScraper.VersionTransform;
        var method = typeof(ScraperRegistry).GetMethod("ApplyTransform",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        Assert.Equal(expected, method.Invoke(null, [scraped, transform]));
    }

    [Theory]
    [InlineData("synologydriveclient.json")]
    [InlineData("zoom.json")]
    [InlineData("openvpn.json")]
    [InlineData("grepwin.json")]
    public void TheRuleComparesTheProductVersionOfTheInstaller(string file)
    {
        Assert.Equal(StageTokens.ProductVersionToken, DefinitionFixture.Load(file).Detection.ExpectedValue);
    }

    [Fact]
    public void AgentRansackReadsItsVersionFromTheInstallerInTheArchive()
    {
        var scraper = DefinitionFixture.Load("agentransack.json").VersionScraper;

        Assert.Equal("FileVersion", scraper.Type);
        Assert.Equal("ZipMsiProductVersion", scraper.Pattern);
    }

    private const string Code = "{11111111-2222-3333-4444-555555555555}";

    private static StageDetection Registry(string expected, string op = "GreaterEquals", string? key = null) => new()
    {
        Type = "RegistryKeyValue",
        RegistryKeyRelative = key ?? @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Code,
        ValueName = "DisplayVersion",
        PropertyType = "Version",
        Operator = op,
        ExpectedValue = expected
    };

    private static StageDetection FileRule(string expected) => new()
    {
        Type = "File",
        FilePath = @"C:\Program Files\Sample",
        FileName = "sample.exe",
        PropertyType = "Version",
        Operator = "GreaterEquals",
        ExpectedValue = expected
    };

    [Theory]
    [InlineData("4.2.19.956", "4.2.19")]
    [InlineData("2026.9.4083.0", "26.9.4083.0")]
    [InlineData("21.0.13.100000002", "21.0.13.10002")]
    [InlineData("21.0.13.1.5", "21.0.13.10005")]
    [InlineData("1.0b", "1.0.0")]
    public void ARuleThatIsNeverTrueTakesThePayloadVersion(string scraped, string productVersion)
    {
        var log = new List<string>();

        var detection = DetectionVersionGuard.Apply(Registry(scraped), Code, productVersion, log.Add);

        Assert.Equal(productVersion, detection.ExpectedValue);
        Assert.Contains(log, line => line.Contains("never true") && line.Contains(productVersion));
    }

    [Theory]
    [InlineData("25.14.2", "25.14.2.1")]
    [InlineData("4.2.19", "4.2.19")]
    public void ARuleThatCanBeTrueIsKept(string rule, string productVersion)
    {
        Assert.Equal(rule, DetectionVersionGuard.Apply(Registry(rule), Code, productVersion).ExpectedValue);
    }

    [Fact]
    public void AnEqualsRuleThatDiffersFromTheProductVersionTakesIt()
    {
        Assert.Equal("18.7.1.1", DetectionVersionGuard.Apply(Registry("18.6.1.1", "IsEquals"), Code, "18.7.1.1").ExpectedValue);
    }

    [Theory]
    [InlineData("4.2.19")]
    [InlineData("4.2.19.0")]
    [InlineData("4.2.20")]
    [InlineData("4.2.19b")]
    public void AGreaterThanRuleThatThePayloadCannotExceedBecomesGreaterEquals(string rule)
    {
        var log = new List<string>();

        var detection = DetectionVersionGuard.Apply(Registry(rule, "GreaterThan"), Code, "4.2.19", log.Add);

        Assert.Equal("GreaterEquals", detection.Operator);
        Assert.Equal("4.2.19", detection.ExpectedValue);
        Assert.Contains(log, line => line.Contains("never true") && line.Contains("GreaterEquals"));
    }

    [Fact]
    public void AGreaterThanRuleBelowThePayloadIsKept()
    {
        var detection = DetectionVersionGuard.Apply(Registry("4.2.18", "GreaterThan"), Code, "4.2.19");

        Assert.Equal("GreaterThan", detection.Operator);
        Assert.Equal("4.2.18", detection.ExpectedValue);
    }

    [Fact]
    public void ARuleOfAnotherKeyIsNotComparedWithThePayload()
    {
        var detection = Registry("9.0", key: @"SOFTWARE\Vendor\Product");

        Assert.Equal("9.0", DetectionVersionGuard.Apply(detection, Code, "1.0").ExpectedValue);
        // The file inside an installer has a version of its own.
        Assert.Equal("1.23.3.8303", DetectionVersionGuard.Apply(FileRule("1.23.3.8303"), Code, "1.23.3").ExpectedValue);
    }

    [Theory]
    [InlineData("9.10b")]
    [InlineData("21.0.13.1.5")]
    [InlineData("21.0.13+10")]
    [InlineData("1.99999999999")]
    public void AValueThatIsNoVersionRefusesTheStageWhereNoPayloadVersionCanReplaceIt(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => DetectionVersionGuard.Apply(FileRule(value), null, null));

        Assert.Contains(value, ex.Message);
        Assert.Contains("sample.exe", ex.Message);
    }

    [Fact]
    public void TheClausesOfACompoundRuleAreEachChecked()
    {
        var detection = new StageDetection { Type = "Compound", Connector = "Or", Clauses = [FileRule("1.2"), FileRule("1.2a")] };

        Assert.Throws<InvalidOperationException>(() => DetectionVersionGuard.Apply(detection, null, null));
    }

    [Fact]
    public void AnOfficeRuleGreaterThanTheBuildTakesTheBuild()
    {
        var detection = DetectionVersionGuard.Apply(FileRule("20527.20194"), null, "16.0.20527.20194", payloadOwnsFiles: true);

        Assert.Equal("16.0.20527.20194", detection.ExpectedValue);
    }

    [Theory]
    [InlineData("20527.20194", "16.0.20527.20194", 0)]
    [InlineData("20527.20100", "16.0.20527.20194", -1)]
    [InlineData("16.0.20600.20000", "20527.20194", 1)]
    [InlineData("2026.9.4083.0", "26.9.4083.0", 0)]
    [InlineData("2026.9.3000.0", "26.9.4083.0", -1)]
    [InlineData("21.0.13+100000002", "21.0.13.10002", 0)]
    [InlineData("21.0.13+10", "21.0.13.10002", -1)]
    [InlineData("21.0.13.1+5", "21.0.13.10005", 0)]
    [InlineData("8.0.514+1", "8.0.514.2", -1)]
    [InlineData("3569", "9.3.3569.1", 0)]
    [InlineData("3568", "9.3.3569.1", -1)]
    [InlineData("9.3.3569.1", "3570", -1)]
    [InlineData("4.2.19.956", "4.2.19", 0)]
    [InlineData("2026.7.0", "2026.7.0", 0)]
    public void AVersionRecordedInAnEarlierFormComparesInTheNewForm(string held, string latest, int expected)
    {
        Assert.Equal(expected, VersionCompare.Compare(held, latest));
    }

    [Theory]
    [InlineData("16.0.20600.20000", "20527.20194")]
    [InlineData("9.3.3600.1", "3569")]
    [InlineData("26.10.1200.0", "2026.9.4083.0")]
    [InlineData("21.0.13.10002", "21.0.13+10")]
    [InlineData("21.0.12+100000002", "21.0.12.10")]
    public void SupersedencePicksTheNewestOlderVersionAcrossForms(string newer, string older)
    {
        LineApplication App(string id, string version) => new(id, "Sample - " + id, version, false, []);
        var packaged = newer.StartsWith("16.", StringComparison.Ordinal) ? "16.0.30000.20000"
            : newer.StartsWith("9.", StringComparison.Ordinal) ? "9.4.4000.1"
            : newer.StartsWith("26.", StringComparison.Ordinal) ? "26.11.100.0" : "21.0.14.7";

        foreach (var applications in new[] { new[] { App("newer", newer), App("older", older) }, [App("older", older), App("newer", newer)] })
            Assert.Equal("newer", SupersedenceLookup.Choose(applications, "Sample - packaged", packaged).Old!.CiId);
    }

    [Theory]
    [InlineData("3569", "9.3.3569.1", 0)]
    [InlineData("3568", "9.3.3569.1", -1)]
    [InlineData("20527.20194", "16.0.20600.20000", -1)]
    [InlineData("21.0.13+100000002", "21.0.13.10002", 0)]
    public void WsusSupersedenceReadsTheEarlierForms(string published, string packaged, int expected)
    {
        Assert.Equal(expected, ApplicationPackagerEngine.Services.Wsus.WsusIdentity.CompareVersion(published, packaged));
    }

    [Theory]
    [InlineData("3.15.2150.0", "3.15.3", -1)]
    [InlineData("3.15.3150.0", "3.15.3", 0)]
    [InlineData("3.15.4150.0", "3.15.3", 1)]
    [InlineData("3.15.3", "3.15.3150.0", 0)]
    [InlineData("3.15.2", "3.15.3150.0", -1)]
    [InlineData("3.15.150.0", "3.15.0", 0)]
    [InlineData("3.15.150.0", "3.15.1", -1)]
    [InlineData("3.13.10150.0", "3.13.10", 0)]
    [InlineData("3.13.9150.0", "3.13.10", -1)]
    [InlineData("3.14.11150.0", "3.15.3", -1)]
    public void APythonInstallerVersionComparesAsThePythonRelease(string site, string vendor, int expected)
    {
        Assert.Equal(expected, VersionCompare.Compare(site, vendor));
        Assert.Equal(expected, VersionCompare.CompareStrict(site, vendor));
    }

    [Theory]
    [InlineData("3.15.2150.0", "3.15.3", "3.15.2")]
    [InlineData("3.15.150.0", "3.15.0", "3.15.0")]
    [InlineData("3.15.3150.0", "3.14.3", "3.15.3150.0")]
    [InlineData("3.15.3150.0", "3.15.3.1", "3.15.3150.0")]
    [InlineData("3.15.3122.0", "3.15.3", "3.15.3122.0")]
    [InlineData("3.15.3150.1", "3.15.3", "3.15.3150.1")]
    [InlineData("1.2.3150.0", "1.3.3", "1.2.3150.0")]
    [InlineData("3.15.100150.0", "3.15.3", "3.15.100150.0")]
    public void APythonInstallerVersionChangesOnlyAgainstTheThreeNumbersOfTheSameRelease(string value, string other, string expected)
    {
        Assert.Equal(expected, EarlierVersionForms.Canonical(value, [other]));
    }

    [Fact]
    public void SupersedencePicksTheNewestPythonInstallerVersionBelowThePackagedRelease()
    {
        LineApplication App(string id, string version) => new(id, "Python - " + id, version, false, []);

        foreach (var applications in new[] { new[] { App("a", "3.15.1150.0"), App("b", "3.15.2150.0") }, [App("b", "3.15.2150.0"), App("a", "3.15.1150.0")] })
            Assert.Equal("b", SupersedenceLookup.Choose(applications, "Python - packaged", "3.15.3").Old!.CiId);
    }

    [Theory]
    [InlineData("3.15.3", "C:\\Program Files\\Python315")]
    [InlineData("3.14.11", "C:\\Program Files\\Python314")]
    [InlineData("3.13.18", "C:\\Program Files\\Python313")]
    public void ThePythonDetectionLooksInTheFolderOfTheStagedRelease(string version, string folder)
    {
        // Measured on CLIENT01 (2026-12-18): the all-users installer puts Python 3.15.3 in C:\Program Files\Python315, and
        // python.exe there reports the file version 3.15.3.
        var detection = StageTokens.ApplyVersionParts(DefinitionFixture.Load("python.json").Detection, version);

        Assert.Equal(folder, detection.FilePath);
        Assert.Equal("python.exe", detection.FileName);
        Assert.True(detection.Is64Bit);
    }

    [Fact]
    public void TheWindowsPowerShellReadingEqualsTheComparison()
    {
        string[] values = ["20527.20194", "16.0.20600.20000", "3569", "3700", "9.3.3569.1", "9.4.3600.1", "2026.9.4083.0", "26.10.1200.0",
            "2025.12.900.0", "2022.1.0.0", "2026.7.0", "21.0.13+100000002", "21.0.13+10", "21.0.13.1+5", "21.0.13.0.3+5", "21.0.13.10",
            "8.0.514+1", "8.0.514.1", "3.15.3150.0", "3.15.3", "3.15.2150.0", "3.15.150.0", "3.15.0", "3.13.10150.0", "3.13.10", "3.15.3122.0", "31", "20.2.30.0", "v1.2.3", "unknown", ""];
        var script = Path.Combine(Path.GetTempPath(), "apkg-forms-" + Guid.NewGuid().ToString("N") + ".ps1");
        var list = "@(" + string.Join(",", values.Select(x => $"'{x}'")) + ")";
        File.WriteAllText(script, EarlierVersionForms.PowerShellFunction + Environment.NewLine
            + $"$all = [string[]]{list}" + Environment.NewLine
            + "foreach ($v in $all) { 'set:' + (ConvertTo-CanonicalVersion $v $all); foreach ($o in $all) { 'pair:' + (ConvertTo-CanonicalVersion $v @($o)) } }");
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }) start.ArgumentList.Add(a);
            using var process = System.Diagnostics.Process.Start(start)!;
            var lines = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim());
            process.WaitForExit();

            var expected = values.SelectMany(x => values.Select(o => "pair:" + EarlierVersionForms.Canonical(x, [o]))
                .Prepend("set:" + EarlierVersionForms.Canonical(x, values)));
            Assert.Equal(expected, lines);
        }
        finally { File.Delete(script); }
    }

    [Fact]
    public void SupersedenceRanksBuildsOfBothOfficeForms()
    {
        LineApplication App(string id, string version) => new(id, $"M365 Apps for Enterprise - {version}", version, false, []);

        var result = SupersedenceLookup.Choose(
            [App("old", "20527.20194"), App("newer", "16.0.20600.20000")],
            "M365 Apps for Enterprise - 16.0.20700.20000", "16.0.20700.20000");

        Assert.Equal("newer", result.Old!.CiId);
    }
}
