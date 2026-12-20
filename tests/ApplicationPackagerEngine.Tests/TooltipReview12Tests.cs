using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 12 (N1 to N7). N1: a baseline never binds a text to another picture, and every entry of the manifest has its origin. N2: the guide shows the query of the image, and the
/// Inactive Devices image shows a client of a builder default name. N3: the test reference describes the tools as they are. N4: the check box rule sees the participle and the adverb, and the
/// analyzer sees any variable that names a program and the commands that no guard makes safe. N5: a GUID is no machine name. N6: the names file of one run. N7: a lab result names the files that it tested.
/// </summary>
public class TooltipReview12Tests
{
    private static string Root() => Compliance.CatalogServiceTests.RepositoryRoot();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string Capture(string name) => Path.Combine(Root(), "tools", "guide-capture", name);

    private static string LabTools(string name) => Path.Combine(Root(), "tools", "lab-tests", name);

    private static Task<(int Exit, string Output)> Ps(string command) => LabSuiteFreshBuildTests.Powershell(command);

    private static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static JsonElement Manifest() => JsonDocument.Parse(Read("docs/images/text-manifest.json")).RootElement.Clone();

    // ----------------------------------------------------------------------------------------------------------------- N1

    private static async Task<(int Exit, string Output)> Collect(string arguments)
    {
        var script = Capture("Update-ImageTextManifest.ps1");
        return await Ps($"$env:GUIDE_OWNER_NAMES = 'zzOwnerName'; $ErrorActionPreference = 'Stop'; try {{ $global:LASTEXITCODE = 0; & '{script}' {arguments}; 'EXIT ' + $LASTEXITCODE }} catch {{ 'THROWN: ' + $_.Exception.Message; exit 3 }}");
    }

    [Theory]
    [InlineData("2026-12-07T10:00:00", "2026-12-09T10:00:00", "older")]   // the text was captured before the picture was written
    [InlineData("2026-12-07T10:00:00", "2026-12-05T10:00:00", "newer")]   // the text was captured after the picture was written (a later capture, an older picture)
    [InlineData("", "2026-12-07T10:00:00", "no capture time")]
    public async Task TheBaselineRefusesAnEntryWhoseTextIsNotFromTheCaptureOfItsImageAndWritesNothing(string captured, string written, string reason)
    {
        var folder = Directory.CreateTempSubdirectory("apd-baseline-").FullName;
        try
        {
            var images = Path.Combine(folder, "images");
            Directory.CreateDirectory(images);
            var good = Path.Combine(images, "good.png");
            var bad = Path.Combine(images, "bad.png");
            File.WriteAllText(good, "good picture");
            File.WriteAllText(bad, "bad picture");
            File.SetLastWriteTime(good, new DateTime(2026, 12, 7, 10, 0, 20));
            File.SetLastWriteTime(bad, DateTime.Parse(written, System.Globalization.CultureInfo.InvariantCulture));
            var manifest = Path.Combine(images, "text-manifest.json");
            var entries = new Dictionary<string, object>
            {
                ["good.png"] = new { Captured = "2026-12-07T10:00:00", Texts = new[] { "Ready" } },
                ["bad.png"] = captured.Length == 0 ? new { Captured = (string?)null, Texts = new[] { "Old" } } : new { Captured = (string?)captured, Texts = new[] { "Old" } },
            };
            File.WriteAllText(manifest, JsonSerializer.Serialize(entries));
            var before = File.ReadAllBytes(manifest);
            var (exit, output) = await Collect($"-Source @() -Images '{images}' -Baseline");
            Assert.True(exit == 0 && output.Contains("EXIT 1", StringComparison.Ordinal), output);
            Assert.Contains("bad.png", output, StringComparison.Ordinal);
            Assert.Contains(reason, output, StringComparison.Ordinal);
            Assert.DoesNotContain("good.png (", output, StringComparison.Ordinal);
            // The run writes nothing: no entry gets a hash while another entry is refused.
            Assert.Equal(before, File.ReadAllBytes(manifest));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task TheBaselineMarksTheEntryItHashedAndASidecarEntryHoldsTheOriginCapture()
    {
        var folder = Directory.CreateTempSubdirectory("apd-origin-").FullName;
        try
        {
            var images = Path.Combine(folder, "images");
            var run = Path.Combine(folder, "run", "light");
            Directory.CreateDirectory(images);
            Directory.CreateDirectory(run);
            var a = Path.Combine(images, "a.png");
            var b = Path.Combine(images, "b.png");
            File.WriteAllText(a, "picture a");
            File.WriteAllText(b, "picture b");
            File.SetLastWriteTime(b, new DateTime(2026, 12, 7, 10, 0, 30));
            File.WriteAllText(Path.Combine(run, "a.png.uia.json"), JsonSerializer.Serialize(new { Image = "a.png", Sha256 = Sha256(a), Captured = "2026-12-07T10:00:00", Texts = new[] { "A" } }));
            var manifest = Path.Combine(images, "text-manifest.json");
            File.WriteAllText(manifest, JsonSerializer.Serialize(new Dictionary<string, object> { ["b.png"] = new { Captured = "2026-12-07T10:00:00", Texts = new[] { "B" } } }));
            var (exit, output) = await Collect($"-Source '{Path.Combine(folder, "run")}' -Images '{images}' -Baseline");
            Assert.True(exit == 0 && output.Contains("EXIT 0", StringComparison.Ordinal), output);
            var root = JsonDocument.Parse(File.ReadAllText(manifest)).RootElement;
            Assert.Equal("capture", root.GetProperty("a.png").GetProperty("Origin").GetString());
            Assert.Equal("baseline", root.GetProperty("b.png").GetProperty("Origin").GetString());
            Assert.Equal(Sha256(b), root.GetProperty("b.png").GetProperty("Sha256").GetString(), ignoreCase: true);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>The 43 entries whose texts were captured later than the last commit of their image when the review 12 read the manifest. Each is captured again, so its texts and its hash come from one capture.</summary>
    public static TheoryData<string> LateEntries => new()
    {
        "core-add-app-step1", "core-add-app-step2-test", "core-add-app-step3", "core-add-app-step5-install", "core-add-app-step6-detection", "core-add-app-step7-review", "core-add-file-pick",
        "core-byo-replacement", "core-catalog", "core-discover-settings", "core-one-click-plan", "core-packages-conflict-dialog", "core-packages-supersedence-confirm-remember",
        "core-packages-supersedence-confirm", "core-script-signing-settings", "core-settings-application-settings", "core-settings-citrix", "core-settings-defaults",
        "core-settings-install-parameters-sources", "core-settings-install-parameters", "core-settings-intune-cve", "core-settings-tools", "core-settings-top", "core-site-switcher-menu",
        "core-workbench-application", "core-workbench-bundle-menu", "core-workbench-detection", "core-workbench-install", "core-workbench-requirements", "core-workbench-review",
        "core-workbench-source-files", "core-workbench-timing", "start-setup-systems", "start-sidebar-default", "tools-collections-site-queries", "tools-collections-templates",
        "tools-compliance-catalog", "tools-compliance-deploy", "tools-compliance-plan", "tools-maintenance-windows-coverage", "tools-maintenance-windows-templates", "tools-pivots-options",
        "tools-site-hygiene-import",
    };

    [Theory]
    [MemberData(nameof(LateEntries))]
    public void AnEntryWhoseTextsWereCapturedAfterItsImageWasCommittedIsFromACaptureThatWroteBothTogether(string id)
    {
        var entry = Manifest().GetProperty(id + ".png");
        Assert.True(entry.TryGetProperty("Origin", out var origin) && origin.GetString() == "capture", $"{id}: the entry is not from a capture (origin '{(entry.TryGetProperty("Origin", out var o) ? o.GetString() : "none")}').");
        Assert.True(entry.TryGetProperty("Sha256", out var hash) && !string.IsNullOrWhiteSpace(hash.GetString()));
    }

    [Fact]
    public void EveryManifestEntryNamesItsOrigin()
    {
        var bad = Manifest().EnumerateObject().Where(e => !(e.Value.TryGetProperty("Origin", out var o) && o.GetString() is "capture" or "baseline")).Select(e => e.Name).ToList();
        Assert.True(bad.Count == 0, "No origin: " + string.Join(", ", bad));
    }

    [RequiresGitHistoryFact]
    public async Task AnEntryThatABaselineHashedHoldsTextsThatWereNotCapturedAfterTheLastCommitOfItsImage()
    {
        var bad = new List<string>();
        foreach (var entry in Manifest().EnumerateObject().Where(e => e.Value.TryGetProperty("Origin", out var o) && o.GetString() == "baseline"))
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root() };
            foreach (var a in new[] { "log", "-1", "--format=%cI", "--", "docs/images/" + entry.Name }) start.ArgumentList.Add(a);
            using var process = System.Diagnostics.Process.Start(start)!;
            var text = (await process.StandardOutput.ReadToEndAsync()).Trim();
            await process.WaitForExitAsync();
            if (text.Length == 0) continue;
            var committed = DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime;
            var captured = DateTime.Parse(entry.Value.GetProperty("Captured").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            // The time of the capture has no zone: a day of room covers every zone.
            if (captured > committed.AddDays(1)) bad.Add($"{entry.Name}: texts captured {captured:s}, image last committed {committed:s}");
        }
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    // ----------------------------------------------------------------------------------------------------------------- N2

    [Fact]
    public void TheGuideShowsTheQueryOfTheImageAndTheCaptureAndTheRecordedTextsOfTheImageHoldIt()
    {
        var scenarios = Read("tools/guide-capture/Capture-Scenarios.ps1");
        var captureQuery = Regex.Match(scenarios, @"\[string\]\$PreviewQuery = '(?<q>[^']+)'").Groups["q"].Value;
        Assert.StartsWith("select ", captureQuery, StringComparison.Ordinal);
        var guide = Read("docs/tools/collections-queries.md").ReplaceLineEndings("\n");
        var block = Regex.Match(guide, @"The image shows this query\. It selects one device by name:\n\n```\n(?<q>[^\n]+)\n```\n\n!\[The WQL Editor tab").Groups["q"].Value;
        Assert.Equal(captureQuery, block);
        Assert.Contains("SMS_R_System.Name = \"CLIENT01\"", block, StringComparison.Ordinal);
        var texts = Manifest().GetProperty("tools-collections-wql.png").GetProperty("Texts").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.Contains(captureQuery, texts);
    }

    [Fact]
    public void TheInactiveDevicesImageShowsARowOfTheBuilderDefaultClient()
    {
        var texts = Manifest().GetProperty("tools-site-hygiene-live-inactive.png").GetProperty("Texts").EnumerateArray().Select(t => t.GetString() ?? "").ToList();
        Assert.Contains("CLIENT01", texts);
        Assert.Contains(texts, t => t.Contains("Past the threshold", StringComparison.Ordinal) || t.Contains("past the inactivity threshold", StringComparison.OrdinalIgnoreCase));
        // The count beside the filter must not say that no row matches ("0 of 1 row" was the image before this review).
        Assert.DoesNotContain(texts, t => t.StartsWith("0 of ", StringComparison.Ordinal) || t.StartsWith("No devices", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.StartsWith("1 of ", StringComparison.Ordinal));
    }

    [Fact]
    public void TheScriptThatMovesTheLastContactIsGuardedKeepsTheSavedValueBeforeTheWriteAndRestoresOnlyItsOwnValue()
    {
        var script = Read("tools/guide-capture/lab-seed/Set-GuideClientContact.ps1");
        Assert.True(script.IndexOf("Assert-LabTarget $Target", StringComparison.Ordinal) is > 0 and var guard && guard < script.IndexOf("New-PSSession", StringComparison.Ordinal));
        Assert.Contains("[ValidateSet('Apply', 'Restore')]", script, StringComparison.Ordinal);
        // The state is saved before the write, so a run that stops after the write can restore.
        var apply = script[script.IndexOf("if ($Action -eq 'Apply')", StringComparison.Ordinal)..];
        Assert.True(apply.IndexOf("Set-Content -LiteralPath $StateFile", StringComparison.Ordinal) < apply.IndexOf("'write'", StringComparison.Ordinal));
        // The write changes a row only while it holds the expected value, and the restore leaves a newer value of the site alone.
        Assert.Contains("AND ((LastDDR IS NULL AND @e IS NULL) OR LastDDR = @e)", script, StringComparison.Ordinal);
        Assert.Contains("the client sent a heartbeat meanwhile", script, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE", script, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT", script, StringComparison.Ordinal);
        // The runbook names both steps, and the capture script says where they go.
        var runbook = Read("tools/guide-capture/RUNBOOK.md");
        Assert.Contains("Set-GuideClientContact.ps1 -Action Apply", runbook, StringComparison.Ordinal);
        Assert.Contains("Set-GuideClientContact.ps1 -Action Restore", runbook, StringComparison.Ordinal);
        Assert.Contains("Set-GuideClientContact.ps1 -Action Apply", Read("tools/guide-capture/Capture-ToolsHygiene.ps1"), StringComparison.Ordinal);
        Assert.DoesNotContain("The view of the inactive devices then has no row.", runbook, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- N3

    [Fact]
    public void TheTestReferenceDescribesTheToolsAsTheyAreNow()
    {
        var text = Read("docs/reference/tests-and-lab-checks.md");
        Assert.DoesNotContain("is not retaken", text, StringComparison.Ordinal);
        Assert.DoesNotContain("The view of the inactive devices then has no row.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("else `C:\\guide\\owner-names.local.txt`),", text, StringComparison.Ordinal);
        // The hash and the exit code, the names file of a run, the baseline rule, the analyzer rules, the GUID rule and the run information.
        foreach (var part in new[]
        {
            "owner-names-<GUID>.local.txt", "older than 60 minutes", "refuses an entry that has no capture time", "origin `capture`", "Start-Job", "-AsSecureString", "whatever the name of the variable is",
            "removes every GUID-shaped token", "run-info.json", "GITFIXTURE", "Set-GuideClientContact.ps1 -Action Apply", "ends with exit code 1 when any image step printed `FAIL` or `REFUSED`",
        })
            Assert.Contains(part, text, StringComparison.Ordinal);
        // The runbook agrees on the names file and on the baseline.
        var runbook = Read("tools/guide-capture/RUNBOOK.md");
        Assert.Contains("owner-names-<GUID>.local.txt", runbook, StringComparison.Ordinal);
        Assert.Contains("refuses an entry that has no capture time", runbook, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------------------------------------------------------- N4a

    private static IEnumerable<string> BoxProblems(string text) =>
        TooltipScanner.CheckBoxColumnProblems("a.xaml", XDocument.Parse($"<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><CheckBox Content=\"{text}\" ToolTip=\"{text}\" /></Grid>", LoadOptions.SetLineInfo));

    /// <summary>Texts of a check box (its content or its tip) that name the box with the verb check or tick or with the participle checked, with a word between: each is refused.</summary>
    public static TheoryData<string> CheckBoxTextsWithAFillerWord => new()
    {
        "Publishes the app when the box is checked", "Publishes the row when the box is then checked", "The row stays always checked", "Rows that were first checked are published",
        "Leave the box also checked", "When the box gets checked, the app is published", "Apps that are automatically checked are published", "A box that has been checked sets the flag",
        "Boxes that are later unchecked are skipped", "Include the rows when the check box is checked", "Check or clear the box", "Check and clear each row", "Check at least one row",
        "Check up to three apps", "Check all of the rows", "Check only the boxes", "Check one or more apps", "Clear or check the boxes", "Check that box", "Check these two rows", "Tick or untick the box",
        "The checkbox is checked", "Leaves the box still checked",
    };

    [Theory]
    [MemberData(nameof(CheckBoxTextsWithAFillerWord))]
    public void TheCheckBoxRuleRefusesTheVerbAndTheParticipleAlsoWithAFillerWordBetweenThemAndTheNoun(string text) => Assert.NotEmpty(BoxProblems(text));

    [Theory]
    [MemberData(nameof(CheckBoxTextsWithAFillerWord))]
    public void TheCheckBoxRuleRefusesTheSameFormsInACheckBoxThatTheCodeBuilds(string text) =>
        Assert.NotEmpty(TooltipScanner.CheckBoxCodeProblems("a.cs", "class A { void M() { var box = new CheckBox { Content = \"" + text + "\" }; } }"));

    [Theory]
    [MemberData(nameof(CheckBoxTextsWithAFillerWord))]
    public void TheProgramTextRuleRefusesTheSameFormsInAnyText(string text) => Assert.Matches(TooltipScanner.CheckBoxForms, text);

    public static TheoryData<string> TextsThatAreNoCheckBox => new()
    {
        "Select the check box of the application.", "Check for a New Version When the App Starts", "Rows are checked against the catalog", "The application is checked on the site every start.",
        "The package is checked for errors", "Check that the rows exist", "Check that application control allows Windows PowerShell", "Checks the site on every start.", "2 of 2 checked.", "Not checked",
        "Check the app in Intune.", "The rows are checked again after the refresh", "Publishes the selected rows.", "Applications are then checked against the site",
    };

    [Theory]
    [MemberData(nameof(TextsThatAreNoCheckBox))]
    public void TheCheckBoxRuleLeavesAValidationAndAStatusAlone(string text)
    {
        // A box that starts with the verb Check is a different, older rule (a label is a noun phrase); the cases here test the forms of this review.
        if (!text.StartsWith("Check ", StringComparison.Ordinal)) Assert.Empty(BoxProblems(text));
        Assert.DoesNotMatch(TooltipScanner.CheckBoxForms, text);
    }

    // ----------------------------------------------------------------------------------------------------------------- N4b

    private sealed record Finding(string File, string Function, string Command, int Line, bool Guarded);

    private static async Task<Finding[]> Analyze(Dictionary<string, string> scripts)
    {
        var folder = Directory.CreateTempSubdirectory("apd-ast12-").FullName;
        try
        {
            var files = new List<string>();
            foreach (var (name, text) in scripts) { var p = Path.Combine(folder, name); File.WriteAllText(p, text); files.Add(p); }
            var (exit, output) = await Ps($"& '{LabTools("Get-UnguardedCommands.ps1")}' -Path @({string.Join(",", files.Select(f => $"'{f}'"))})");
            Assert.True(exit == 0, output);
            return JsonSerializer.Deserialize<Finding[]>(output[output.IndexOf('[')..], new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>A script text, the command that the analyzer must report, and whether the guard before it makes it safe. A mutation of a script: another name for the variable of the call, another kind of call.</summary>
    public static TheoryData<string, string, bool> ProgramCalls => new()
    {
        { "& $exe --help", "call", false },
        { "& $cmd /c dir", "call", false },
        { "& $program", "call", false },
        { "& $app --run", "call", false },
        { "$binary = 'C:\\x\\y.exe'\n& $binary", "call", false },
        { "$p = Join-Path $PSScriptRoot 'tool.exe'\n& $p", "call", false },
        { "& \"$env:ProgramFiles\\x\\y.exe\" a", "call", false },
        { "& 'C:\\x\\y.exe' a", "C:\\x\\y.exe", false },
        { "& (Join-Path $root 'y.exe') a", "call", false },
        { "function F([string]$Run) { & $Run }", "call", false },
        { "function F { $x = 'a'; $x = { 1 }; & $x }", "call", false },
        { "Start-Process $x", "Start-Process", false },
        { "Start-Process -FilePath $path", "Start-Process", false },
        { "Assert-LabMachine\n& $exe --help", "call", true },
        { "Assert-LabMachine\nStart-Process $x", "Start-Process", true },
        { "Start-Job { 1 }", "Start-Job", false },
        { "Assert-LabMachine\nStart-Job { 1 }", "Start-Job", false },
        { "$j = Start-Job { 1 }\nWait-Job $j", "Wait-Job", false },
        { "Get-Credential", "Get-Credential", false },
        { "Get-Credential -Message 'x'", "Get-Credential", false },
        { "Read-Host 'Name'", "Read-Host", false },
        { "Read-Host -AsSecureString", "Read-Host", false },
        { "Read-Host -Prompt 'x'", "Read-Host", false },
        { "ConvertTo-X -AsSecureString", "prompt", false },
        { "Show-Something -Prompt 'x'", "prompt", false },
    };

    [Theory]
    [MemberData(nameof(ProgramCalls))]
    public async Task TheAnalyzerReportsAProgramCalledThroughAnyVariableNameAndTheForbiddenCommandsAndHonoursTheGuardOnlyForTheFirst(string text, string command, bool guarded)
    {
        var findings = await Analyze(new() { ["case.ps1"] = text });
        Assert.Contains(findings, f => f.Command == command && f.Guarded == guarded);
        Assert.DoesNotContain(findings, f => f.Command == command && f.Guarded != guarded);
    }

    public static TheoryData<string> NoProgramCalls => new()
    {
        "$block = { 1 }\n& $block",
        "function F([scriptblock]$Body) { & $Body }",
        "function F([scriptblock]$Body) { try { & $Body } catch { 1 } }",
        "& { 1 }",
        "& (Join-Path $PSScriptRoot 'other.ps1') -A 1",
        "& \".\\package-$Name.ps1\" -B 2",
        "& $DotNet build x.csproj",
        "Write-Host 'x'",
        "$s = Get-Content x\nSet-Content y $s",
    };

    [Theory]
    [MemberData(nameof(NoProgramCalls))]
    public async Task TheAnalyzerLeavesAScriptBlockACallOfAScriptAndABuildAlone(string text) => Assert.Empty(await Analyze(new() { ["case.ps1"] = text }));

    [Fact]
    public async Task ARealScriptWithTheVariableOfItsProgramRenamedIsReportedAndTheOriginalIsNot()
    {
        // A mutation of a real script: the call of the app command line, with another variable name and the guard taken out.
        var original = Read("tools/guide-capture/Capture-PackagesPage.ps1").ReplaceLineEndings("\n");
        Assert.Contains("& $cli --application '7zip'", original, StringComparison.Ordinal);
        var renamed = original.Replace("& $cli --application '7zip'", "& $renamedProgram --application '7zip'", StringComparison.Ordinal).Replace("Assert-LabMachine", "# guard removed", StringComparison.Ordinal);
        var findings = await Analyze(new() { ["Capture-PackagesPage.ps1"] = renamed });
        Assert.Contains(findings, f => f.Command == "call" && !f.Guarded);
        var untouched = await Analyze(new() { ["Capture-PackagesPage.ps1"] = original });
        Assert.DoesNotContain(untouched, f => !f.Guarded);
    }

    // ----------------------------------------------------------------------------------------------------------------- N5

    private static async Task<string> Kinds(string text)
    {
        var scan = Capture("IdentifierScan.ps1");
        var (exit, output) = await Ps($"$env:COMPUTERNAME = 'CLIENT01'; $env:GUIDE_OWNER_NAMES = 'zzOwnerName'; . '{scan}'; $t = @'\n{text}\n'@; (Find-IdentifierKinds $t (Get-IdentifierPatterns -UsersFolder)) -join ','");
        Assert.True(exit == 0, output);
        return output.Trim();
    }

    [Theory]
    [InlineData("{E9FAF0E5-DC93-494E-848C-4BF89FEE18DA}")]
    [InlineData("E9FAF0E5-DC93-494E-848C-4BF89FEE18DA")]
    [InlineData("{E9FAF0E5DC93494E848C4BF89FEE18DA}")]
    [InlineData("{E9FAF0E5 DC93 494E 848C 4BF89FEE18DA}")]
    [InlineData("E9FAF0E5 - DC93 - 494E - 848C - 4BF89FEE18DA")]
    [InlineData("{E9FAF0E5-DC93-494E-848C 4BF89FEE18DA}")]
    [InlineData("{E9FAFOE5-DC93-494E-848C-4BF89FEEI8DA}")]   // 0 read as O, 1 read as I
    [InlineData("{E9FAF0E5 DC93 494E 848C 4BF89FEEl8DA}")]   // spaces and 1 read as l
    [InlineData("{E9FAFoE5.DC93.494E.848C.4BF89FEE18DA}")]
    [InlineData("Product code {E9FAF0E5-DC93-494E-848C-4BF89FEE18DA} installed")]
    [InlineData("{1CA1C0DE-1234-DC93-848C-4BF89FEE18DA}")]
    [InlineData("{1234ABCD-5678-90AB-CDEF-DC9300000000}")]
    public async Task AGuidIsNoMachineNameWhateverTheOcrDidToTheHyphensAndTheDigits(string text) => Assert.Equal("", await Kinds(text));

    [Theory]
    [InlineData("DC93", "NonBuilderName")]
    [InlineData("dc93.contoso.com", "NonBuilderName")]
    [InlineData("host DC93 is down", "NonBuilderName")]
    [InlineData("CLIENT02", "NonBuilderName")]
    [InlineData("{E9FAF0E5-DC93-494E-848C-4BF89FEE18DA} DC93", "NonBuilderName")]
    [InlineData("DC93 {E9FAF0E5 DC93 494E 848C 4BF89FEE18DA}", "NonBuilderName")]
    [InlineData("WSUS01 and E9FAF0E5-1234-494E-848C-4BF89FEE18DA", "NonBuilderName")]
    public async Task ARealMachineNameStillStopsTheScanAlsoNextToAGuid(string text, string expected) => Assert.Equal(expected, await Kinds(text));

    [Fact]
    public void TheGuidTokensAreRemovedOnlyBeforeTheMachineNameCheck()
    {
        var script = Read("tools/guide-capture/IdentifierScan.ps1");
        Assert.Contains("$script:GuidPattern =", script, StringComparison.Ordinal);
        Assert.Contains("$_.Kind -eq 'NonBuilderName'", script, StringComparison.Ordinal);
    }

    [Fact]
    public void NoRecordedTextOfAGuideImageHoldsAMachineNameOutsideItsGuidTokens()
    {
        var guid = new Regex(Regex.Match(Read("tools/guide-capture/IdentifierScan.ps1"), @"\$script:GuidPattern = '(?<p>[^']+)'").Groups["p"].Value, RegexOptions.CultureInvariant);
        var name = new Regex(Regex.Match(Read("tools/guide-capture/IdentifierScan.ps1"), @"\$script:NonBuilderNamePattern = '(?<p>[^']+)'").Groups["p"].Value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var bad = new List<string>();
        foreach (var entry in Manifest().EnumerateObject())
            foreach (var text in entry.Value.GetProperty("Texts").EnumerateArray().Select(t => guid.Replace(t.GetString() ?? "", " ")))
                if (name.Match(text) is { Success: true } m) bad.Add($"{entry.Name}: '{m.Value}'");
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad.Distinct()));
    }

    // ----------------------------------------------------------------------------------------------------------------- N6

    private static string NoNames(string scan) => $"$env:COMPUTERNAME = 'DEVBOX01'; $env:USERNAME = 'someone'; $env:GUIDE_OWNER_NAMES = 'zzHarnessOwner'; . '{scan}'; function Invoke-Command {{ param($Session, $ScriptBlock, $ArgumentList) $a = @($ArgumentList); & $ScriptBlock @a }}; ";

    [Fact]
    public async Task EachRunGetsItsOwnNamesFileNameWithAGuidInTheFolderOfTheLock()
    {
        var (exit, output) = await Ps($". '{Capture("IdentifierScan.ps1")}'; $one = New-OwnerNamesFileName; $two = New-OwnerNamesFileName; $three = New-OwnerNamesFileName 'C:\\x'; Write-Output ('OWNER_PATHS:' + $one + '|' + $two + '|' + $three)");
        Assert.Equal(0, exit);
        var line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(text => text.StartsWith("OWNER_PATHS:", StringComparison.Ordinal)));
        var lines = line["OWNER_PATHS:".Length..].Split('|');
        Assert.Equal(3, lines.Length);
        Assert.All(lines.Take(2), l => Assert.Matches(@"^C:\\guide\\owner-names-[0-9a-f]{32}\.local\.txt$", l));
        Assert.NotEqual(lines[0], lines[1]);
        Assert.StartsWith(@"C:\x\owner-names-", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheNamesFileOfARunIsReadableByTheCurrentUserOnlyAndTheNamesAreInIt()
    {
        var folder = Directory.CreateTempSubdirectory("apd-names-").FullName;
        try
        {
            var file = Path.Combine(folder, "owner-names-" + Guid.NewGuid().ToString("N") + ".local.txt");
            var (exit, output) = await Ps("$ErrorActionPreference = 'Stop'; " + NoNames(Capture("IdentifierScan.ps1"))
                + $"$p = Publish-OwnerNames 'session' -File '{file}'; if ($p -ne '{file}') {{ throw 'path' }}; $acl = Get-Acl -LiteralPath '{file}'; "
                + "$me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User; "
                + "'PROTECTED ' + $acl.AreAccessRulesProtected; "
                + "'RULES ' + (@($acl.Access | ForEach-Object { $_.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value }) -join ','); "
                + "'ME ' + $me.Value; 'NAMES ' + ((Get-Content -LiteralPath '" + file + "') -join ',')");
            Assert.True(exit == 0, output);
            Assert.Contains("PROTECTED True", output, StringComparison.Ordinal);
            var rules = Regex.Match(output, @"RULES (?<r>\S+)").Groups["r"].Value.Split(',');
            var me = Regex.Match(output, @"ME (?<m>\S+)").Groups["m"].Value;
            Assert.Equal([me], rules.Distinct().ToArray());
            Assert.Contains("zzHarnessOwner", output, StringComparison.Ordinal);
            Assert.Contains("DEVBOX01", output, StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task TheStartOfARunDeletesTheNamesFilesOfEarlierRunsThatAreOlderThanAnHourAndKeepsTheFreshOnesAndSaysWhatItDeleted()
    {
        var folder = Directory.CreateTempSubdirectory("apd-names-").FullName;
        try
        {
            string Make(string name, int minutesOld)
            {
                var p = Path.Combine(folder, name);
                File.WriteAllText(p, "somebody");
                File.SetLastWriteTime(p, DateTime.Now.AddMinutes(-minutesOld));
                return p;
            }
            var killed = Make("owner-names-" + new string('a', 32) + ".local.txt", 180);
            var legacy = Make("owner-names.local.txt", 400);
            var running = Make("owner-names-" + new string('b', 32) + ".local.txt", 5);
            var other = Make("keep-me.txt", 500);
            var file = Path.Combine(folder, "owner-names-" + new string('c', 32) + ".local.txt");
            var (exit, output) = await Ps("$ErrorActionPreference = 'Stop'; " + NoNames(Capture("IdentifierScan.ps1")) + $"$null = Publish-OwnerNames 'session' -File '{file}'");
            Assert.True(exit == 0, output);
            Assert.False(File.Exists(killed));
            Assert.False(File.Exists(legacy));
            Assert.True(File.Exists(running), "The file of a run that started 5 minutes ago belongs to a run that may be going on.");
            Assert.True(File.Exists(other), "Only names files are touched.");
            Assert.True(File.Exists(file));
            Assert.Contains("Removed a leftover names file of an earlier run: " + Path.GetFileName(killed), output, StringComparison.Ordinal);
            Assert.Contains("Removed a leftover names file of an earlier run: owner-names.local.txt", output, StringComparison.Ordinal);
            Assert.DoesNotContain(Path.GetFileName(running), output, StringComparison.Ordinal);
            Assert.DoesNotContain("somebody", output, StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void TheHarnessUsesAFileOfItsOwnPerRunPassesItToTheCommandAndRemovesItInTheCleanup()
    {
        var run = Read("tools/lab-tests/Run-InSession.ps1");
        Assert.Contains("$ownerFile = New-OwnerNamesFileName", run, StringComparison.Ordinal);
        Assert.True(run.IndexOf("$ownerFile = New-OwnerNamesFileName", StringComparison.Ordinal) < run.IndexOf("New-PSSession", StringComparison.Ordinal), "The name is set before the session opens, so the cleanup knows it also when the write failed half way.");
        Assert.Contains("Publish-OwnerNames $session -File $ownerFile", run, StringComparison.Ordinal);
        Assert.Contains("$env:GUIDE_OWNER_NAMES_FILE = '$ownerFile'", run, StringComparison.Ordinal);
        Assert.Contains("Remove-Item -LiteralPath $ownerFile -Force", run, StringComparison.Ordinal);
        Assert.Contains("Remove-Item -LiteralPath $f -Force", run, StringComparison.Ordinal);
        // The removal runs in the outer finally block (the one that starts a line), also when the lock was never taken.
        var finallyAt = run.IndexOf("\nfinally {", StringComparison.Ordinal);
        Assert.True(finallyAt > 0);
        Assert.True(run.IndexOf("Remove-Item -LiteralPath $f -Force", StringComparison.Ordinal) > finallyAt, "The names file is removed before and apart from the lock cleanup.");
        Assert.True(run.IndexOf("Remove-Item -LiteralPath $ownerFile", StringComparison.Ordinal) > finallyAt);
    }

    // ----------------------------------------------------------------------------------------------------------------- N7

    private static string Trx(params (string Method, string Outcome, string Class)[] tests)
    {
        var defs = string.Concat(tests.Select((t, i) => $"<UnitTest name=\"{t.Method}\" id=\"{i:D8}-0000-0000-0000-000000000000\"><TestMethod className=\"{t.Class}\" name=\"{t.Method}\" /></UnitTest>"));
        var results = string.Concat(tests.Select((t, i) => $"<UnitTestResult testId=\"{i:D8}-0000-0000-0000-000000000000\" testName=\"{t.Method}\" outcome=\"{t.Outcome}\" />"));
        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?><TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>{results}</Results><TestDefinitions>{defs}</TestDefinitions></TestRun>";
    }

    private const string FixtureClass = "ApplicationPackagerEngine.Tests.GuideImages.GuideImageStalenessTests";

    [Fact]
    public async Task TheRunInformationHoldsTheCommitTheTreeTheHashOfTheManifestAndTheGitFixturesByName()
    {
        var folder = Directory.CreateTempSubdirectory("apd-runinfo-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "build-manifest.json"), "{\"Version\":1,\"Inputs\":{},\"Outputs\":{},\"Repository\":{\"CommitId\":\"abc123\",\"TreeId\":\"def456\",\"Dirty\":true}}");
            var results = Path.Combine(folder, "results");
            Directory.CreateDirectory(results);
            File.WriteAllText(Path.Combine(results, "slice-001.trx"), Trx(("AnAlpha", "Passed", FixtureClass), ("ABeta", "Passed", FixtureClass), ("TheStaleImagesOfTheRepositoryAreReported", "NotExecuted", FixtureClass), ("Other", "Passed", "X.Y.Other")));
            var (exit, output) = await Ps($". '{LabTools("Assert-FreshBuild.ps1")}'; $i = Write-LabRunInfo -Root '{folder}' -Results '{results}' -RequireGitFixtures -GitProgram $true; 'FAILURES ' + @($i.Failures).Count");
            Assert.True(exit == 0 && output.Contains("FAILURES 0", StringComparison.Ordinal), output);
            var info = JsonDocument.Parse(File.ReadAllText(Path.Combine(results, "run-info.json"))).RootElement;
            Assert.Equal("abc123", info.GetProperty("CommitId").GetString());
            Assert.Equal("def456", info.GetProperty("TreeId").GetString());
            Assert.Equal(Sha256(Path.Combine(folder, "build-manifest.json")), info.GetProperty("ManifestSha256").GetString(), ignoreCase: true);
            var names = info.GetProperty("GitFixtures").EnumerateArray().Select(f => f.GetProperty("Name").GetString()).ToList();
            Assert.Equal(["ABeta", "AnAlpha"], names);
            Assert.Equal(2, info.GetProperty("GitFixturesPassed").GetInt32());
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData("false", "The program pwsh (PowerShell 7) is not on this computer.")]
    [InlineData("true", "")]
    public async Task ASkippedGitFixtureNamesPwshWhenPwshIsTheMissingProgram(string pwshOnComputer, string expectedNote)
    {
        var folder = Directory.CreateTempSubdirectory("apd-runinfo-").FullName;
        try
        {
            var results = Path.Combine(folder, "results");
            Directory.CreateDirectory(results);
            File.WriteAllText(Path.Combine(results, "slice-001.trx"), Trx(("ABeta", "NotExecuted", FixtureClass)));
            var (exit, output) = await Ps($". '{LabTools("Assert-FreshBuild.ps1")}'; $i = Write-LabRunInfo -Root '{folder}' -Results '{results}' -RequireGitFixtures -GitProgram $true -PowerShell7 ${pwshOnComputer}; $i.Failures");
            Assert.Equal(0, exit);
            Assert.Contains("The git fixture ABeta did not pass: NotExecuted.", output, StringComparison.Ordinal);
            if (expectedNote.Length > 0) Assert.Contains(expectedNote, output, StringComparison.Ordinal);
            else Assert.DoesNotContain("pwsh", output, StringComparison.Ordinal);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData("Skipped", true, "did not pass")]
    [InlineData("Failed", true, "did not pass")]
    [InlineData("NotExecuted", true, "did not pass")]
    [InlineData("Skipped", false, "")]
    public async Task WithGitOnTheComputerAGitFixtureThatDidNotPassIsAFailureOfTheRun(string outcome, bool gitOnComputer, string expected)
    {
        var folder = Directory.CreateTempSubdirectory("apd-runinfo-").FullName;
        try
        {
            var results = Path.Combine(folder, "results");
            Directory.CreateDirectory(results);
            File.WriteAllText(Path.Combine(results, "slice-001.trx"), Trx(("AnAlpha", "Passed", FixtureClass), ("ABeta", outcome, FixtureClass)));
            var (exit, output) = await Ps($". '{LabTools("Assert-FreshBuild.ps1")}'; $i = Write-LabRunInfo -Root '{folder}' -Results '{results}' -RequireGitFixtures -GitProgram ${(gitOnComputer ? "true" : "false")}; $i.Failures");
            Assert.Equal(0, exit);
            if (expected.Length > 0) Assert.Contains(expected, output, StringComparison.Ordinal);
            else Assert.True(output.Trim().Length == 0, output);
            // A computer with git and no fixture in the result is a failure too.
            File.WriteAllText(Path.Combine(results, "slice-001.trx"), Trx(("Other", "Passed", "X.Y.Other")));
            var (exit2, output2) = await Ps($". '{LabTools("Assert-FreshBuild.ps1")}'; $i = Write-LabRunInfo -Root '{folder}' -Results '{results}' -RequireGitFixtures -GitProgram ${(gitOnComputer ? "true" : "false")}; $i.Failures");
            Assert.Equal(0, exit2);
            if (gitOnComputer) Assert.Contains("No git fixture is in the result", output2, StringComparison.Ordinal);
            else Assert.True(output2.Trim().Length == 0, output2);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [RequiresGitProgramFact]
    public async Task TheTreeIdThatTheBuildRecordsEqualsTheTreeOfTheCommitOfTheSameFilesAndTheIndexIsNotTouched()
    {
        var folder = Directory.CreateTempSubdirectory("apd-tree-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, ".gitignore"), "bin/\n");
            Directory.CreateDirectory(Path.Combine(folder, "bin"));
            File.WriteAllText(Path.Combine(folder, "bin", "ignored.dll"), "x");
            File.WriteAllText(Path.Combine(folder, "a.txt"), "first");
            var script = $"$ErrorActionPreference = 'Stop'; . '{LabTools("Assert-FreshBuild.ps1")}'; Set-Location '{folder}'; "
                + "git init -q 2>&1 | Out-Null; git config user.email a@b.c; git config user.name t; git config core.autocrlf false; git add -A; git commit -q -m one; "
                + "$clean = Get-RepositoryState '" + folder + "'; 'CLEAN ' + $clean.Dirty; "
                + "Set-Content a.txt 'second'; Set-Content new.txt 'new'; Set-Content build-manifest.json '{}'; "
                + "$dirty = Get-RepositoryState '" + folder + "'; 'DIRTY ' + $dirty.Dirty; "
                + "git status --porcelain | ForEach-Object { 'STATUS ' + $_ }; "
                + "git add -A; git reset -q build-manifest.json; git commit -q -m two; "
                + "$tree = (git rev-parse 'HEAD^{tree}'); 'EQUAL ' + ($dirty.TreeId -eq $tree); 'COMMIT ' + $dirty.CommitId.Length";
            var (exit, output) = await Ps(script);
            Assert.True(exit == 0, output);
            Assert.Contains("CLEAN False", output, StringComparison.Ordinal);
            Assert.Contains("DIRTY True", output, StringComparison.Ordinal);
            Assert.Contains("EQUAL True", output, StringComparison.Ordinal);
            Assert.Contains("COMMIT 40", output, StringComparison.Ordinal);
            // The repository index is the one of before: the files are still shown as changed (not staged by the call).
            Assert.Contains("STATUS  M a.txt", output, StringComparison.Ordinal);
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheBuildStepRecordsTheRepositoryStateAndTheSuiteRunnerWritesTheRunInformationAndFailsWhenAGitFixtureDidNotPass()
    {
        Assert.Contains("$after.Repository = Get-RepositoryState $Root", Read("tools/lab-tests/Build-ForLab.ps1"), StringComparison.Ordinal);
        var suite = Read("tools/lab-tests/Run-LabSuite.ps1");
        Assert.Contains("Write-LabRunInfo -Root $Root -Results $Results -RequireGitFixtures", suite, StringComparison.Ordinal);
        Assert.Contains("RUNINFO commit=", suite, StringComparison.Ordinal);
        Assert.Contains("GITFIXTURE $($g.Outcome) $($g.Name)", suite, StringComparison.Ordinal);
        Assert.Contains("$failures.Add(\"run-info :: $m\")", suite, StringComparison.Ordinal);
        // The tests that the info lists exist under the class name that the script uses, and each of them carries an attribute that skips where git is missing.
        var methods = typeof(GuideImages.GuideImageStalenessTests).GetMethods().Where(m => m.GetCustomAttributes(typeof(RequiresGitProgramFactAttribute), false).Length > 0).Select(m => m.Name).ToList();
        Assert.Equal(9, methods.Count);
        Assert.Equal(FixtureClass, typeof(GuideImages.GuideImageStalenessTests).FullName);
        Assert.Contains("TheStaleImagesOfTheRepositoryAreReported", typeof(GuideImages.GuideImageStalenessTests).GetMethods().Where(m => m.GetCustomAttributes(typeof(RequiresGitHistoryFactAttribute), false).Length > 0).Select(m => m.Name));
    }
}
